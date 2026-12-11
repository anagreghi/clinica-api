using System.ComponentModel.DataAnnotations;
using ClinicaApi.Dominio;

namespace ClinicaApi.Contratos;

public sealed class NovoAgendamentoRequest
{
    /// <example>individual</example>
    [Required(ErrorMessage = "Informe o serviço.")]
    public string? ServicoId { get; set; }

    /// <example>marina</example>
    [Required(ErrorMessage = "Informe o profissional.")]
    public string? ProfissionalId { get; set; }

    /// <summary>Data e hora local da clínica, sem fuso. Ex.: 2026-12-16T14:00:00</summary>
    [Required(ErrorMessage = "Informe a data e o horário.")]
    public DateTime? Inicio { get; set; }

    public Modalidade Modalidade { get; set; } = Modalidade.Presencial;

    [Required(ErrorMessage = "Informe o nome.")]
    [StringLength(100, MinimumLength = 3, ErrorMessage = "O nome deve ter entre 3 e 100 caracteres.")]
    public string? Nome { get; set; }

    [Required(ErrorMessage = "Informe o e-mail.")]
    [EmailAddress(ErrorMessage = "Informe um e-mail válido.")]
    [StringLength(200)]
    public string? Email { get; set; }

    [Required(ErrorMessage = "Informe o telefone.")]
    [RegularExpression(@"^\(?\d{2}\)?[\s-]?9?\d{4}[\s-]?\d{4}$",
        ErrorMessage = "Informe o telefone com DDD, ex.: (43) 99999-9999.")]
    public string? Telefone { get; set; }

    [StringLength(500, ErrorMessage = "A mensagem pode ter no máximo 500 caracteres.")]
    public string? Mensagem { get; set; }

    [DeveSerVerdadeiro(ErrorMessage = "É preciso consentir com o uso dos dados para o agendamento (LGPD).")]
    public bool ConsentimentoLgpd { get; set; }
}

[AttributeUsage(AttributeTargets.Property)]
public sealed class DeveSerVerdadeiroAttribute : ValidationAttribute
{
    public override bool IsValid(object? value) => value is true;
}

public sealed record ServicoResponse(
    string Id, string Nome, string Descricao, int DuracaoMinutos, decimal Valor, bool PermiteOnline);

public sealed record JanelaResponse(DayOfWeek Dia, string Inicio, string Fim);

public sealed record ProfissionalResponse(
    string Id, string Nome, string Registro, string Abordagem, string Bio,
    IReadOnlyList<string> Servicos, IReadOnlyList<JanelaResponse> Expediente);

public sealed record HorariosProfissionalResponse(string ProfissionalId, string Nome, IReadOnlyList<string> Horarios);

public sealed record DiaDisponivelResponse(DateOnly Data, DayOfWeek DiaSemana, IReadOnlyList<HorariosProfissionalResponse> Profissionais);

public sealed record DisponibilidadeResponse(string ServicoId, int DuracaoMinutos, IReadOnlyList<DiaDisponivelResponse> Dias);

public sealed record AgendamentoResponse(
    string Protocolo,
    StatusAgendamento Status,
    ServicoResponse Servico,
    string ProfissionalId,
    string Profissional,
    DateTime Inicio,
    DateTime Fim,
    Modalidade Modalidade,
    string NomePaciente,
    DateTime PodeCancelarAte);

public sealed record AgendamentoCriadoResponse(AgendamentoResponse Agendamento, string CodigoAcesso, string Aviso);

public static class Mapeamento
{
    public static ServicoResponse ParaResposta(this Servico s) =>
        new(s.Id, s.Nome, s.Descricao, s.DuracaoMinutos, s.Valor, s.PermiteOnline);

    public static ProfissionalResponse ParaResposta(this Profissional p) =>
        new(p.Id, p.Nome, p.Registro, p.Abordagem, p.Bio,
            p.Servicos.Select(s => s.ServicoId).Order().ToList(),
            p.Janelas.OrderBy(j => j.Dia).ThenBy(j => j.Inicio)
                .Select(j => new JanelaResponse(j.Dia, Hora(j.Inicio), Hora(j.Fim))).ToList());

    public static AgendamentoResponse ParaResposta(this Agendamento a, DateTime podeCancelarAte) =>
        new(a.Protocolo, a.Status, a.Servico!.ParaResposta(), a.ProfissionalId, a.Profissional!.Nome,
            a.Inicio, a.Fim, a.Modalidade, a.NomePaciente, podeCancelarAte);

    public static string Hora(TimeOnly t) => t.ToString("HH:mm");
}
