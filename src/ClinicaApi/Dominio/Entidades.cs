namespace ClinicaApi.Dominio;

public enum Modalidade
{
    Presencial,
    Online,
}

public enum StatusAgendamento
{
    Confirmado,
    Cancelado,
}

public sealed class Servico
{
    public required string Id { get; set; }
    public required string Nome { get; set; }
    public required string Descricao { get; set; }
    public int DuracaoMinutos { get; set; }
    public decimal Valor { get; set; }
    public bool PermiteOnline { get; set; }
    public int Ordem { get; set; }
}

public sealed class Profissional
{
    public required string Id { get; set; }
    public required string Nome { get; set; }
    public required string Registro { get; set; }
    public required string Abordagem { get; set; }
    public required string Bio { get; set; }
    public List<JanelaAtendimento> Janelas { get; set; } = [];
    public List<ProfissionalServico> Servicos { get; set; } = [];
}

/// <summary>Faixa de horário em que o profissional atende num dia da semana.</summary>
public sealed class JanelaAtendimento
{
    public int Id { get; set; }
    public required string ProfissionalId { get; set; }
    public DayOfWeek Dia { get; set; }
    public TimeOnly Inicio { get; set; }
    public TimeOnly Fim { get; set; }
}

/// <summary>Quais serviços cada profissional atende.</summary>
public sealed class ProfissionalServico
{
    public required string ProfissionalId { get; set; }
    public required string ServicoId { get; set; }
}

public sealed class Agendamento
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string Protocolo { get; set; }

    public required string ServicoId { get; set; }
    public Servico? Servico { get; set; }
    public required string ProfissionalId { get; set; }
    public Profissional? Profissional { get; set; }

    /// <summary>Horário local da clínica.</summary>
    public DateTime Inicio { get; set; }
    public DateTime Fim { get; set; }
    public Modalidade Modalidade { get; set; }
    public StatusAgendamento Status { get; set; } = StatusAgendamento.Confirmado;

    public required string NomePaciente { get; set; }
    public required string Email { get; set; }
    public required string Telefone { get; set; }
    public string? Mensagem { get; set; }

    /// <summary>SHA-256 do código de acesso; o código em si só é mostrado ao paciente na criação.</summary>
    public required byte[] CodigoAcessoHash { get; set; }

    public DateTime CriadoEmUtc { get; set; }
    public DateTime? CanceladoEmUtc { get; set; }
}
