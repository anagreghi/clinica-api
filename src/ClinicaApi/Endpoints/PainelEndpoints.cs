using ClinicaApi.Agenda;
using ClinicaApi.Contratos;
using ClinicaApi.Dados;
using ClinicaApi.Dominio;
using ClinicaApi.Painel;
using ClinicaApi.Protecao;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClinicaApi.Endpoints;

/// <summary>Rotas da equipe da clínica: cada profissional vê e cancela só as suas sessões; a administração, todas.</summary>
public static class PainelEndpoints
{
    public const string LimiteLogin = "painel-login";

    public static void MapPainel(this IEndpointRouteBuilder app)
    {
        var painel = app.MapGroup("/api/painel").WithTags("Painel da clínica");

        painel.MapPost("/login", Entrar)
            .RequireRateLimiting(LimiteLogin)
            .WithSummary("Troca usuário e senha por um token")
            .WithDescription("O usuário é `adm` ou o id do profissional. Envie o token nas outras rotas do painel: `Authorization: Bearer {token}`. Vale por 8 horas.");

        var protegido = painel.MapGroup("").AddEndpointFilter(async (ctx, proximo) =>
        {
            var acesso = ctx.HttpContext.RequestServices.GetRequiredService<AcessoPainel>();
            if (acesso.Validar(ctx.HttpContext.Request.Headers.Authorization) is { } usuario)
            {
                ctx.HttpContext.Items[typeof(UsuarioPainel)] = usuario;
                return await proximo(ctx);
            }
            return TypedResults.Problem("Entre com seu usuário e senha.", statusCode: StatusCodes.Status401Unauthorized);
        }).ProducesProblem(StatusCodes.Status401Unauthorized);

        protegido.MapGet("/agendamentos", Listar)
            .WithSummary("Agenda da clínica ou do profissional que entrou")
            .WithDescription("Sessões do período, com os dados do paciente. Sem `de`, começa hoje; sem `ate`, vai até o fim da agenda aberta.");

        protegido.MapPost("/agendamentos/{protocolo}/cancelar", Cancelar)
            .WithSummary("Cancela uma sessão pela clínica, sem o prazo exigido do paciente")
            .WithDescription("Sessão de outro profissional responde 404, como se não existisse.");

        protegido.MapGet("/bloqueios", ListarBloqueios)
            .WithSummary("Períodos sem atendimento, de hoje em diante");

        protegido.MapPost("/bloqueios", Bloquear)
            .WithSummary("Marca datas e horários em que o profissional não atende")
            .WithDescription("Os horários somem de `/api/disponibilidade` e não aceitam reserva. As horas valem para cada dia " +
                             "do período; sem elas, bloqueia o dia inteiro. Sessões já marcadas não são canceladas.");

        protegido.MapDelete("/bloqueios/{id:int}", Desbloquear)
            .WithSummary("Remove um bloqueio e reabre os horários");
    }

    private static UsuarioPainel UsuarioDe(HttpContext http) => (UsuarioPainel)http.Items[typeof(UsuarioPainel)]!;

    private static Results<Ok<LoginResponse>, ProblemHttpResult> Entrar(
        LoginRequest pedido, AcessoPainel acesso, ProtecaoLogin protecao, Visitante visitante, HttpContext http)
    {
        http.Response.Headers.CacheControl = "no-store";
        var (bloqueado, login) = protecao.Tentar(pedido.Usuario, visitante.Chave(http),
            () => acesso.Entrar(pedido.Usuario, pedido.Senha));
        if (bloqueado)
            return TypedResults.Problem("Muitas tentativas. Aguarde alguns minutos.", statusCode: StatusCodes.Status429TooManyRequests);

        return login is var (token, expira, usuario)
            ? TypedResults.Ok(new LoginResponse(token, expira, usuario.ProfissionalId))
            : TypedResults.Problem("Usuário ou senha incorretos.", statusCode: StatusCodes.Status401Unauthorized);
    }

    private static async Task<Ok<List<AgendamentoPainelResponse>>> Listar(
        DateOnly? de, DateOnly? ate, string? profissionalId,
        ClinicaDbContext db, AgendaService agenda, HttpContext http, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store"; // dados pessoais

        var somenteDe = UsuarioDe(http).ProfissionalId;
        var inicio = (de ?? DateOnly.FromDateTime(agenda.AgoraLocal)).ToDateTime(TimeOnly.MinValue);
        var consulta = db.Agendamentos.AsNoTracking()
            .Include(a => a.Servico)
            .Include(a => a.Profissional)
            .Where(a => a.Inicio >= inicio)
            .Where(a => somenteDe == null || a.ProfissionalId == somenteDe)
            .Where(a => profissionalId == null || a.ProfissionalId == profissionalId);
        if (ate is { } ultimo && ultimo < DateOnly.MaxValue)
        {
            var fim = ultimo.AddDays(1).ToDateTime(TimeOnly.MinValue);
            consulta = consulta.Where(a => a.Inicio < fim);
        }

        var sessoes = await consulta.OrderBy(a => a.Inicio).ThenBy(a => a.ProfissionalId).ToListAsync(ct);
        return TypedResults.Ok(sessoes.Select(a => a.ParaPainel()).ToList());
    }

    private static async Task<Ok<List<BloqueioResponse>>> ListarBloqueios(
        ClinicaDbContext db, AgendaService agenda, HttpContext http, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        var somenteDe = UsuarioDe(http).ProfissionalId;
        var hoje = DateOnly.FromDateTime(agenda.AgoraLocal);
        var bloqueios = await db.Bloqueios.AsNoTracking()
            .Where(b => b.Ate >= hoje && (somenteDe == null || b.ProfissionalId == somenteDe))
            .OrderBy(b => b.De).ThenBy(b => b.HoraInicio).ThenBy(b => b.Id)
            .ToListAsync(ct);
        return TypedResults.Ok(bloqueios.Select(b => b.ParaResposta()).ToList());
    }

    private static async Task<Results<Ok<BloqueioCriadoResponse>, ValidationProblem>> Bloquear(
        NovoBloqueioRequest pedido, ClinicaDbContext db, AgendaService agenda, HttpContext http, CancellationToken ct)
    {
        var usuario = UsuarioDe(http);
        var profissionalId = pedido.ProfissionalId ?? usuario.ProfissionalId;
        if (!usuario.Administrador && profissionalId != usuario.ProfissionalId)
            return Invalido("profissionalId", "Você só pode bloquear a própria agenda.");
        if (profissionalId is null || !await db.Profissionais.AnyAsync(p => p.Id == profissionalId, ct))
            return Invalido("profissionalId", "Escolha o profissional.");
        if (pedido.Ate < DateOnly.FromDateTime(agenda.AgoraLocal))
            return Invalido("ate", "Esse período já passou.");

        var (bloqueio, sessoes) = await agenda.BloquearAsync(new Bloqueio
        {
            ProfissionalId = profissionalId, De = pedido.De!.Value, Ate = pedido.Ate!.Value,
            HoraInicio = pedido.HoraInicio, HoraFim = pedido.HoraFim,
        }, ct);
        return TypedResults.Ok(new BloqueioCriadoResponse(bloqueio.ParaResposta(), sessoes));

        static ValidationProblem Invalido(string campo, string erro) =>
            TypedResults.ValidationProblem(new Dictionary<string, string[]> { [campo] = [erro] });
    }

    private static async Task<Results<NoContent, NotFound<ProblemDetails>>> Desbloquear(
        int id, ClinicaDbContext db, HttpContext http, CancellationToken ct)
    {
        var somenteDe = UsuarioDe(http).ProfissionalId;
        var removidos = await db.Bloqueios
            .Where(b => b.Id == id && (somenteDe == null || b.ProfissionalId == somenteDe))
            .ExecuteDeleteAsync(ct);
        return removidos > 0
            ? TypedResults.NoContent()
            : TypedResults.NotFound(new ProblemDetails
            {
                Status = StatusCodes.Status404NotFound, Title = "Não encontrado", Detail = "Bloqueio não encontrado.",
            });
    }

    private static async Task<Results<Ok<AgendamentoPainelResponse>, NotFound<ProblemDetails>>> Cancelar(
        string protocolo, AgendaService agenda, HttpContext http, CancellationToken ct) =>
        await agenda.CancelarPelaClinicaAsync(protocolo, UsuarioDe(http).ProfissionalId, ct) is { } agendamento
            ? TypedResults.Ok(agendamento.ParaPainel())
            : TypedResults.NotFound(new ProblemDetails
            {
                Status = StatusCodes.Status404NotFound, Title = "Não encontrado", Detail = "Agendamento não encontrado.",
            });
}
