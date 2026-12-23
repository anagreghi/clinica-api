using ClinicaApi.Agenda;
using ClinicaApi.Contratos;
using ClinicaApi.Dados;
using ClinicaApi.Dominio;
using ClinicaApi.Painel;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClinicaApi.Endpoints;

/// <summary>Rotas da equipe da clínica: ver a agenda completa e cancelar sessões.</summary>
public static class PainelEndpoints
{
    public const string LimiteLogin = "painel-login";

    public static void MapPainel(this IEndpointRouteBuilder app)
    {
        var painel = app.MapGroup("/api/painel").WithTags("Painel da clínica");

        painel.MapPost("/login", Entrar)
            .RequireRateLimiting(LimiteLogin)
            .WithSummary("Troca a senha da equipe por um token")
            .WithDescription("Envie o token nas outras rotas do painel: `Authorization: Bearer {token}`. Vale por 8 horas.");

        var protegido = painel.MapGroup("/agendamentos").AddEndpointFilter(async (ctx, proximo) =>
        {
            var acesso = ctx.HttpContext.RequestServices.GetRequiredService<AcessoPainel>();
            return acesso.TokenValido(ctx.HttpContext.Request.Headers.Authorization)
                ? await proximo(ctx)
                : TypedResults.Problem("Entre com a senha da equipe.", statusCode: StatusCodes.Status401Unauthorized);
        }).ProducesProblem(StatusCodes.Status401Unauthorized);

        protegido.MapGet("/", Listar)
            .WithSummary("Agenda da clínica")
            .WithDescription("Sessões do período, com os dados do paciente. Sem `de`, começa hoje; sem `ate`, vai até o fim da agenda aberta.");

        protegido.MapPost("/{protocolo}/cancelar", Cancelar)
            .WithSummary("Cancela uma sessão pela clínica, sem o prazo exigido do paciente");
    }

    private static Results<Ok<LoginResponse>, ProblemHttpResult> Entrar(LoginRequest pedido, AcessoPainel acesso) =>
        acesso.Entrar(pedido.Senha) is var (token, expira)
            ? TypedResults.Ok(new LoginResponse(token, expira))
            : TypedResults.Problem("Senha incorreta.", statusCode: StatusCodes.Status401Unauthorized);

    private static async Task<Ok<List<AgendamentoPainelResponse>>> Listar(
        DateOnly? de, DateOnly? ate, string? profissionalId,
        ClinicaDbContext db, AgendaService agenda, HttpResponse resposta, CancellationToken ct)
    {
        resposta.Headers.CacheControl = "no-store"; // dados pessoais

        var inicio = (de ?? DateOnly.FromDateTime(agenda.AgoraLocal)).ToDateTime(TimeOnly.MinValue);
        var consulta = db.Agendamentos.AsNoTracking()
            .Include(a => a.Servico)
            .Include(a => a.Profissional)
            .Where(a => a.Inicio >= inicio)
            .Where(a => profissionalId == null || a.ProfissionalId == profissionalId);
        if (ate is { } ultimo)
        {
            var fim = ultimo.AddDays(1).ToDateTime(TimeOnly.MinValue);
            consulta = consulta.Where(a => a.Inicio < fim);
        }

        var sessoes = await consulta.OrderBy(a => a.Inicio).ThenBy(a => a.ProfissionalId).ToListAsync(ct);
        return TypedResults.Ok(sessoes.Select(a => a.ParaPainel()).ToList());
    }

    private static async Task<Results<Ok<AgendamentoPainelResponse>, NotFound<ProblemDetails>>> Cancelar(
        string protocolo, AgendaService agenda, CancellationToken ct) =>
        await agenda.CancelarPelaClinicaAsync(protocolo, ct) is { } agendamento
            ? TypedResults.Ok(agendamento.ParaPainel())
            : TypedResults.NotFound(new ProblemDetails
            {
                Status = StatusCodes.Status404NotFound, Title = "Não encontrado", Detail = "Agendamento não encontrado.",
            });
}
