using ClinicaApi.Dominio;

namespace ClinicaApi.Agenda;

public abstract record ResultadoCriacao
{
    public sealed record Criado(Agendamento Agendamento, string CodigoAcesso) : ResultadoCriacao;
    public sealed record Invalido(Dictionary<string, string[]> Erros) : ResultadoCriacao;
    public sealed record Indisponivel(string Motivo) : ResultadoCriacao;
}

public abstract record ResultadoCancelamento
{
    public sealed record Cancelado(Agendamento Agendamento) : ResultadoCancelamento;
    public sealed record NaoEncontrado : ResultadoCancelamento;
    public sealed record NaoPermitido(string Motivo) : ResultadoCancelamento;
}

/// <summary>Horários livres de um profissional num dia.</summary>
public sealed record HorariosDoDia(DateOnly Data, Profissional Profissional, IReadOnlyList<TimeOnly> Horarios);
