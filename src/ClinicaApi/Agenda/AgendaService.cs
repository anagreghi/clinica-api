using ClinicaApi.Contratos;
using ClinicaApi.Dados;
using ClinicaApi.Dominio;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace ClinicaApi.Agenda;

/// <summary>Regras de agenda: horários livres, criação, consulta e cancelamento de sessões.</summary>
public sealed class AgendaService(ClinicaDbContext db, TimeProvider relogio, IOptions<AgendaOptions> opcoes)
{
    // serializa "verificar horário livre + gravar" dentro do processo; o índice único no banco
    // é a segunda barreira contra reserva dupla
    private static readonly SemaphoreSlim Trava = new(1, 1);

    private readonly AgendaOptions _regras = opcoes.Value;
    private readonly TimeZoneInfo _fuso = TimeZoneInfo.FindSystemTimeZoneById(opcoes.Value.FusoHorario);

    public DateTime AgoraLocal => TimeZoneInfo.ConvertTime(relogio.GetUtcNow(), _fuso).DateTime;
    private DateOnly Hoje => DateOnly.FromDateTime(AgoraLocal);
    private bool AgendaAberta(DateOnly data) => data >= Hoje && data <= Hoje.AddDays(_regras.DiasAFrente);
    private static ResultadoCriacao HorarioIndisponivel => new ResultadoCriacao.Indisponivel(
        "Esse horário não está disponível. Consulte GET /api/disponibilidade para ver os horários livres.");
    private TimeSpan Intervalo => TimeSpan.FromMinutes(_regras.IntervaloMinutos);

    public async Task<IReadOnlyList<HorariosDoDia>> DisponibilidadeAsync(
        Servico servico, string? profissionalId, DateOnly? somenteData, CancellationToken ct)
    {
        var profissionais = await db.Profissionais.AsNoTracking()
            .Include(p => p.Janelas)
            .Where(p => p.Servicos.Any(s => s.ServicoId == servico.Id))
            .Where(p => profissionalId == null || p.Id == profissionalId)
            .OrderBy(p => p.Nome)
            .ToListAsync(ct);

        if (somenteData is { } pedida && !AgendaAberta(pedida))
            return [];

        var inicio = somenteData ?? Hoje;
        var fim = somenteData ?? Hoje.AddDays(_regras.DiasAFrente);
        var ocupados = await OcupadosAsync(profissionais.Select(p => p.Id).ToList(), inicio, fim, ct);

        var bloqueios = await BloqueiosAsync(profissionais.Select(p => p.Id).ToList(), inicio, fim, ct);

        var resultado = new List<HorariosDoDia>();
        for (var dia = inicio; dia <= fim; dia = dia.AddDays(1))
        {
            foreach (var p in profissionais)
            {
                var horarios = GerarHorarios(servico, p, dia, ocupados.GetValueOrDefault(p.Id, []), bloqueios[p.Id]);
                if (horarios.Count > 0)
                    resultado.Add(new HorariosDoDia(dia, p, horarios));
            }
        }
        return resultado;
    }

    public async Task<ResultadoCriacao> CriarAsync(NovoAgendamentoRequest pedido, CancellationToken ct)
    {
        var erros = new Dictionary<string, string[]>();
        var servico = await db.Servicos.FindAsync([pedido.ServicoId], ct);
        var profissional = await db.Profissionais
            .Include(p => p.Janelas)
            .Include(p => p.Servicos)
            .FirstOrDefaultAsync(p => p.Id == pedido.ProfissionalId, ct);

        if (servico is null)
            erros["servicoId"] = ["Serviço não encontrado."];
        if (profissional is null)
            erros["profissionalId"] = ["Profissional não encontrado."];
        else if (servico is not null && profissional.Servicos.All(s => s.ServicoId != servico.Id))
            erros["profissionalId"] = [$"{profissional.Nome} não atende {servico.Nome}."];
        if (servico is { PermiteOnline: false } && pedido.Modalidade == Modalidade.Online)
            erros["modalidade"] = [$"{servico.Nome} é feita apenas presencialmente."];
        if (erros.Count > 0)
            return new ResultadoCriacao.Invalido(erros);

        var inicio = pedido.Inicio!.Value;
        var data = DateOnly.FromDateTime(inicio);

        if (!AgendaAberta(data))
            return HorarioIndisponivel;

        await Trava.WaitAsync(ct);
        try
        {
            var ocupados = await OcupadosAsync([profissional!.Id], data, data, ct);
            var bloqueios = await BloqueiosAsync([profissional.Id], data, data, ct);
            var livres = GerarHorarios(servico!, profissional, data,
                ocupados.GetValueOrDefault(profissional.Id, []), bloqueios[profissional.Id]);
            if (!livres.Contains(TimeOnly.FromDateTime(inicio)) || inicio.Second != 0 || inicio.Millisecond != 0)
                return HorarioIndisponivel;

            var codigo = CodigoAcesso.Gerar();
            var agendamento = new Agendamento
            {
                Protocolo = await NovoProtocoloAsync(data, ct),
                ServicoId = servico!.Id,
                Servico = servico,
                ProfissionalId = profissional.Id,
                Profissional = profissional,
                Inicio = inicio,
                Fim = inicio.AddMinutes(servico.DuracaoMinutos),
                Modalidade = pedido.Modalidade,
                NomePaciente = pedido.Nome!.Trim(),
                Email = pedido.Email!.Trim(),
                Telefone = pedido.Telefone!.Trim(),
                Mensagem = string.IsNullOrWhiteSpace(pedido.Mensagem) ? null : pedido.Mensagem.Trim(),
                CodigoAcessoHash = CodigoAcesso.Hash(codigo),
                CriadoEmUtc = relogio.GetUtcNow().UtcDateTime,
            };
            db.Agendamentos.Add(agendamento);

            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                return new ResultadoCriacao.Indisponivel("Esse horário acabou de ser reservado. Escolha outro.");
            }

            return new ResultadoCriacao.Criado(agendamento, codigo);
        }
        finally
        {
            Trava.Release();
        }
    }

    public async Task<Agendamento?> BuscarAsync(string protocolo, string? codigo, CancellationToken ct)
    {
        var agendamento = await db.Agendamentos
            .Include(a => a.Servico)
            .Include(a => a.Profissional)
            .FirstOrDefaultAsync(a => a.Protocolo == protocolo.ToUpperInvariant(), ct);

        // código errado responde igual a protocolo inexistente: não revela quais protocolos existem
        return agendamento is not null && CodigoAcesso.Confere(codigo, agendamento.CodigoAcessoHash) ? agendamento : null;
    }

    public async Task<ResultadoCancelamento> CancelarAsync(string protocolo, string? codigo, CancellationToken ct)
    {
        var agendamento = await BuscarAsync(protocolo, codigo, ct);
        if (agendamento is null)
            return new ResultadoCancelamento.NaoEncontrado();
        if (agendamento.Status == StatusAgendamento.Cancelado)
            return new ResultadoCancelamento.NaoPermitido("Este agendamento já foi cancelado.");
        if (AgoraLocal > PodeCancelarAte(agendamento))
            return new ResultadoCancelamento.NaoPermitido(
                $"O cancelamento online é possível até {_regras.PrazoCancelamentoHoras} horas antes da sessão. Entre em contato com a clínica.");

        agendamento.Status = StatusAgendamento.Cancelado;
        agendamento.CanceladoEmUtc = relogio.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
        return new ResultadoCancelamento.Cancelado(agendamento);
    }

    /// <summary>Cancelamento feito pela equipe: não exige código nem prazo. Repetir a chamada não muda nada.</summary>
    /// <param name="somenteDe">Restringe às sessões deste profissional; null permite qualquer uma.</param>
    public async Task<Agendamento?> CancelarPelaClinicaAsync(string protocolo, string? somenteDe, CancellationToken ct)
    {
        var agendamento = await db.Agendamentos
            .Include(a => a.Servico)
            .Include(a => a.Profissional)
            .Where(a => somenteDe == null || a.ProfissionalId == somenteDe)
            .FirstOrDefaultAsync(a => a.Protocolo == protocolo.ToUpperInvariant(), ct);

        if (agendamento is { Status: StatusAgendamento.Confirmado })
        {
            agendamento.Status = StatusAgendamento.Cancelado;
            agendamento.CanceladoEmUtc = relogio.GetUtcNow().UtcDateTime;
            await db.SaveChangesAsync(ct);
        }
        return agendamento;
    }

    /// <summary>Tira o período da agenda aberta. Sessões já marcadas nele continuam valendo e são contadas no retorno.</summary>
    public async Task<(Bloqueio Bloqueio, int SessoesMarcadas)> BloquearAsync(Bloqueio bloqueio, CancellationToken ct)
    {
        // mesma trava do agendamento: nenhuma reserva entra entre gravar o bloqueio e contar as sessões
        await Trava.WaitAsync(ct);
        try
        {
            db.Bloqueios.Add(bloqueio);
            await db.SaveChangesAsync(ct);

            var agora = AgoraLocal;
            var de = bloqueio.De.ToDateTime(TimeOnly.MinValue);
            var ate = bloqueio.Ate.AddDays(1).ToDateTime(TimeOnly.MinValue);
            var sessoes = await db.Agendamentos.AsNoTracking()
                .Where(a => a.ProfissionalId == bloqueio.ProfissionalId && a.Status == StatusAgendamento.Confirmado)
                .Where(a => a.Inicio >= de && a.Inicio < ate && a.Fim > agora)
                .Select(a => new { a.Inicio, a.Fim })
                .ToListAsync(ct);
            return (bloqueio, sessoes.Count(s => bloqueio.Atinge(s.Inicio, s.Fim)));
        }
        finally
        {
            Trava.Release();
        }
    }

    public DateTime PodeCancelarAte(Agendamento agendamento) =>
        agendamento.Inicio.AddHours(-_regras.PrazoCancelamentoHoras);

    /// <summary>Monta a grade de horários do dia e retira o que já passou, o que é cedo demais e o que conflita.</summary>
    private List<TimeOnly> GerarHorarios(
        Servico servico, Profissional profissional, DateOnly data, IReadOnlyList<(DateTime Inicio, DateTime Fim)> ocupados,
        IEnumerable<Bloqueio> bloqueios)
    {
        if (!AgendaAberta(data) || Feriados.EhFeriado(data))
            return [];

        var limite = AgoraLocal.AddHours(_regras.AntecedenciaMinimaHoras);
        var duracao = TimeSpan.FromMinutes(servico.DuracaoMinutos);
        var passo = duracao + Intervalo;
        var horarios = new List<TimeOnly>();

        foreach (var janela in profissional.Janelas.Where(j => j.Dia == data.DayOfWeek))
        {
            for (var t = janela.Inicio.ToTimeSpan(); t + duracao <= janela.Fim.ToTimeSpan(); t += passo)
            {
                var inicio = data.ToDateTime(TimeOnly.FromTimeSpan(t));
                var fim = inicio + duracao;
                var conflita = ocupados.Any(o => inicio < o.Fim + Intervalo && o.Inicio < fim + Intervalo)
                    || bloqueios.Any(b => b.Atinge(inicio, fim));
                if (inicio >= limite && !conflita)
                    horarios.Add(TimeOnly.FromTimeSpan(t));
            }
        }

        horarios.Sort();
        return horarios;
    }

    private async Task<Dictionary<string, List<(DateTime Inicio, DateTime Fim)>>> OcupadosAsync(
        List<string> profissionalIds, DateOnly de, DateOnly ate, CancellationToken ct)
    {
        var inicio = de.ToDateTime(TimeOnly.MinValue);
        var fim = ate.AddDays(1).ToDateTime(TimeOnly.MinValue);
        var sessoes = await db.Agendamentos.AsNoTracking()
            .Where(a => profissionalIds.Contains(a.ProfissionalId) && a.Status == StatusAgendamento.Confirmado)
            .Where(a => a.Inicio < fim && a.Fim > inicio)
            .Select(a => new { a.ProfissionalId, a.Inicio, a.Fim })
            .ToListAsync(ct);

        return sessoes
            .GroupBy(s => s.ProfissionalId)
            .ToDictionary(g => g.Key, g => g.Select(s => (s.Inicio, s.Fim)).ToList());
    }

    private async Task<ILookup<string, Bloqueio>> BloqueiosAsync(
        List<string> profissionalIds, DateOnly de, DateOnly ate, CancellationToken ct) =>
        (await db.Bloqueios.AsNoTracking()
            .Where(b => profissionalIds.Contains(b.ProfissionalId) && b.De <= ate && b.Ate >= de)
            .ToListAsync(ct)).ToLookup(b => b.ProfissionalId);

    private async Task<string> NovoProtocoloAsync(DateOnly data, CancellationToken ct)
    {
        while (true)
        {
            var protocolo = $"ACL-{data:yyMMdd}-{System.Security.Cryptography.RandomNumberGenerator.GetString(CodigoAcesso.Alfabeto, 4)}";
            if (!await db.Agendamentos.AnyAsync(a => a.Protocolo == protocolo, ct))
                return protocolo;
        }
    }
}
