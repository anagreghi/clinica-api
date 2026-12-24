using ClinicaApi.Agenda;
using ClinicaApi.Contratos;
using ClinicaApi.Dados;
using ClinicaApi.Notificacoes;
using ClinicaApi.Protecao;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClinicaApi.Endpoints;

public static class ClinicaEndpoints
{
    public const string LimiteAgendamento = "agendamentos";

    public static void MapClinica(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api");

        api.MapGet("/servicos", ListarServicos)
            .WithTags("Clínica")
            .WithSummary("Lista os atendimentos oferecidos");

        api.MapGet("/profissionais", ListarProfissionais)
            .WithTags("Clínica")
            .WithSummary("Lista a equipe, os serviços que cada um atende e o expediente");

        api.MapGet("/disponibilidade", Disponibilidade)
            .WithTags("Agenda")
            .WithSummary("Horários livres de um serviço")
            .WithDescription(
                "Considera o expediente de cada profissional, a duração do serviço, o intervalo entre sessões, " +
                "feriados nacionais (inclusive os móveis), a antecedência mínima e as sessões já marcadas. " +
                "Sem `data`, devolve os próximos dias em que a agenda está aberta.");

        var agendamentos = api.MapGroup("/agendamentos").WithTags("Agendamentos");

        agendamentos.MapPost("/", Criar)
            .RequireRateLimiting(LimiteAgendamento)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .WithSummary("Agenda uma sessão")
            .WithDescription("Devolve o protocolo e um código de acesso, exibido só nesta resposta, " +
                             $"que deve ser enviado no header `{CodigoAcesso.Header}` para consultar ou cancelar.");

        agendamentos.MapGet("/{protocolo}", Consultar)
            .WithName("ConsultarAgendamento")
            .WithSummary("Consulta um agendamento")
            .WithDescription($"Exige o header `{CodigoAcesso.Header}`.");

        agendamentos.MapPost("/{protocolo}/cancelar", Cancelar)
            .WithSummary("Cancela um agendamento")
            .WithDescription($"Exige o header `{CodigoAcesso.Header}`. Permitido até o prazo de cancelamento (padrão: 24 h antes).");
    }

    private static async Task<Ok<List<ServicoResponse>>> ListarServicos(ClinicaDbContext db, CancellationToken ct)
    {
        var servicos = await db.Servicos.AsNoTracking().OrderBy(s => s.Ordem).ToListAsync(ct);
        return TypedResults.Ok(servicos.Select(s => s.ParaResposta()).ToList());
    }

    private static async Task<Ok<List<ProfissionalResponse>>> ListarProfissionais(ClinicaDbContext db, CancellationToken ct)
    {
        var profissionais = await db.Profissionais.AsNoTracking()
            .Include(p => p.Janelas)
            .Include(p => p.Servicos)
            .OrderBy(p => p.Nome)
            .ToListAsync(ct);
        return TypedResults.Ok(profissionais.Select(p => p.ParaResposta()).ToList());
    }

    private static async Task<Results<Ok<DisponibilidadeResponse>, NotFound<ProblemDetails>>> Disponibilidade(
        string servicoId, string? profissionalId, DateOnly? data,
        ClinicaDbContext db, AgendaService agenda, CancellationToken ct)
    {
        var servico = await db.Servicos.AsNoTracking().FirstOrDefaultAsync(s => s.Id == servicoId, ct);
        if (servico is null)
            return NaoEncontrado("Serviço não encontrado.");

        var horarios = await agenda.DisponibilidadeAsync(servico, profissionalId, data, ct);
        var dias = horarios
            .GroupBy(h => h.Data)
            .Select(g => new DiaDisponivelResponse(g.Key, g.Key.DayOfWeek,
                g.Select(h => new HorariosProfissionalResponse(
                    h.Profissional.Id, h.Profissional.Nome, h.Horarios.Select(Mapeamento.Hora).ToList())).ToList()))
            .ToList();

        return TypedResults.Ok(new DisponibilidadeResponse(servico.Id, servico.DuracaoMinutos, dias));
    }

    private static async Task<Results<CreatedAtRoute<AgendamentoCriadoResponse>, ValidationProblem, Conflict<ProblemDetails>, ProblemHttpResult>> Criar(
        NovoAgendamentoRequest pedido, AgendaService agenda, LimiteDeReservas limite, Visitante visitante,
        FilaDeAvisos avisos, ILogger<FilaDeAvisos> log, HttpContext http, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store"; // dados pessoais e código de acesso

        var quem = visitante.Chave(http);
        if (limite.Registrar(quem) is not { } uso)
            return TypedResults.Problem(
                "Você atingiu o limite de agendamentos por dia. Tente amanhã ou fale com a clínica.",
                statusCode: StatusCodes.Status429TooManyRequests);

        ResultadoCriacao? resultado = null;
        try
        {
            resultado = await agenda.CriarAsync(pedido, ct);
        }
        finally
        {
            if (resultado is not ResultadoCriacao.Criado)
                limite.Devolver(quem, uso);
        }

        switch (resultado)
        {
            case ResultadoCriacao.Criado(var agendamento, var codigo):
                if (!avisos.Enfileirar(agendamento))
                    log.LogWarning("Fila de avisos cheia; {Protocolo} não foi avisado", agendamento.Protocolo);

                var resposta = new AgendamentoCriadoResponse(
                    agendamento.ParaResposta(agenda.PodeCancelarAte(agendamento)),
                    codigo,
                    $"Guarde o código de acesso: ele não é exibido novamente e é exigido no header {CodigoAcesso.Header}.");
                return TypedResults.CreatedAtRoute(resposta, "ConsultarAgendamento", new { protocolo = agendamento.Protocolo });

            case ResultadoCriacao.Invalido(var erros):
                return TypedResults.ValidationProblem(erros);

            case ResultadoCriacao.Indisponivel(var motivo):
                return TypedResults.Conflict(Problema(StatusCodes.Status409Conflict, "Horário indisponível", motivo));

            default:
                throw new InvalidOperationException("Resultado de criação desconhecido.");
        }
    }

    private static async Task<Results<Ok<AgendamentoResponse>, NotFound<ProblemDetails>>> Consultar(
        string protocolo, [FromHeader(Name = CodigoAcesso.Header)] string? codigo,
        AgendaService agenda, HttpContext http, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        var agendamento = await agenda.BuscarAsync(protocolo, codigo, ct);
        return agendamento is null
            ? NaoEncontrado("Agendamento não encontrado ou código de acesso incorreto.")
            : TypedResults.Ok(agendamento.ParaResposta(agenda.PodeCancelarAte(agendamento)));
    }

    private static async Task<Results<Ok<AgendamentoResponse>, NotFound<ProblemDetails>, UnprocessableEntity<ProblemDetails>>> Cancelar(
        string protocolo, [FromHeader(Name = CodigoAcesso.Header)] string? codigo,
        AgendaService agenda, HttpContext http, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        return await agenda.CancelarAsync(protocolo, codigo, ct) switch
        {
            ResultadoCancelamento.Cancelado(var a) => TypedResults.Ok(a.ParaResposta(agenda.PodeCancelarAte(a))),
            ResultadoCancelamento.NaoPermitido(var motivo) =>
                TypedResults.UnprocessableEntity(Problema(StatusCodes.Status422UnprocessableEntity, "Cancelamento não permitido", motivo)),
            _ => NaoEncontrado("Agendamento não encontrado ou código de acesso incorreto."),
        };
    }

    private static NotFound<ProblemDetails> NaoEncontrado(string detalhe) =>
        TypedResults.NotFound(Problema(StatusCodes.Status404NotFound, "Não encontrado", detalhe));

    private static ProblemDetails Problema(int status, string titulo, string detalhe) =>
        new() { Status = status, Title = titulo, Detail = detalhe };
}
