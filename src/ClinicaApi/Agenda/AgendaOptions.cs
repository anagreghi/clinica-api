using System.ComponentModel.DataAnnotations;

namespace ClinicaApi.Agenda;

/// <summary>Regras configuráveis da agenda (seção "Agenda" do appsettings).</summary>
public sealed class AgendaOptions
{
    /// <summary>Fuso horário da clínica (IANA). Todos os horários da API são locais deste fuso.</summary>
    [Required]
    public string FusoHorario { get; set; } = "America/Sao_Paulo";

    [Range(0, 168)]
    public int AntecedenciaMinimaHoras { get; set; } = 12;

    [Range(1, 90)]
    public int DiasAFrente { get; set; } = 21;

    /// <summary>Intervalo obrigatório entre uma sessão e a próxima do mesmo profissional.</summary>
    [Range(0, 60)]
    public int IntervaloMinutos { get; set; } = 10;

    /// <summary>O paciente pode cancelar até esta quantidade de horas antes da sessão.</summary>
    [Range(0, 168)]
    public int PrazoCancelamentoHoras { get; set; } = 24;

    /// <summary>Limite de novos agendamentos por IP a cada minuto.</summary>
    [Range(1, 10_000)]
    public int AgendamentosPorMinuto { get; set; } = 5;

    /// <summary>Limite de sessões marcadas pelo mesmo visitante (IP) em 24 horas.</summary>
    [Range(1, 10_000)]
    public int AgendamentosPorDia { get; set; } = 5;
}
