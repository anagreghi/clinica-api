using System.ComponentModel.DataAnnotations;
using ClinicaApi.Dominio;

namespace ClinicaApi.Contratos;

public sealed class LoginRequest
{
    /// <summary>"adm" ou o id do profissional.</summary>
    [Required(ErrorMessage = "Informe o usuário.")]
    [StringLength(50)]
    public string? Usuario { get; set; }

    [Required(ErrorMessage = "Informe a senha.")]
    [StringLength(RegrasDeSenha.Maximo, ErrorMessage = "A senha tem no máximo 128 caracteres.")]
    public string? Senha { get; set; }
}

/// <param name="Token">Vai no header <c>Authorization: Bearer {token}</c>. O site guarda só na memória.</param>
/// <param name="ExpiraEmUtc">Limite de 12 horas; antes disso, a sessão vence com 15 minutos sem uso.</param>
/// <param name="Metodo">Como entrou: <c>senha</c> ou <c>passkey</c>.</param>
public sealed record LoginResponse(string Token, DateTime ExpiraEmUtc, string? ProfissionalId, string Usuario, string Metodo);

public sealed class NovoBloqueioRequest : IValidatableObject
{
    /// <summary>Obrigatório para a administração; o profissional bloqueia sempre a própria agenda.</summary>
    [StringLength(30)]
    public string? ProfissionalId { get; set; }

    [Required(ErrorMessage = "Informe a data inicial.")]
    public DateOnly? De { get; set; }

    [Required(ErrorMessage = "Informe a data final.")]
    public DateOnly? Ate { get; set; }

    /// <summary>Vale para cada dia do período. Sem as duas horas, bloqueia o dia inteiro.</summary>
    public TimeOnly? HoraInicio { get; set; }
    public TimeOnly? HoraFim { get; set; }

    private const int AnoMaximo = 2200;

    public IEnumerable<ValidationResult> Validate(ValidationContext contexto)
    {
        if (Ate < De)
            yield return new("A data final não pode ser antes da inicial.", [nameof(Ate)]);
        else if (De is { } de && Ate is { } ate && ate.DayNumber - de.DayNumber > 366)
            yield return new("O período pode ter no máximo um ano.", [nameof(Ate)]);
        if (Ate?.Year > AnoMaximo)
            yield return new("Informe uma data final válida.", [nameof(Ate)]);
        if (HoraInicio is null != HoraFim is null)
            yield return new("Informe as duas horas, ou nenhuma para o dia inteiro.", [nameof(HoraFim)]);
        else if (HoraFim <= HoraInicio)
            yield return new("A hora final precisa ser depois da inicial.", [nameof(HoraFim)]);
    }
}

public sealed record BloqueioResponse(
    int Id, string ProfissionalId, DateOnly De, DateOnly Ate, TimeOnly? HoraInicio, TimeOnly? HoraFim);

/// <param name="SessoesMarcadas">Sessões confirmadas dentro do período: não são canceladas automaticamente.</param>
public sealed record BloqueioCriadoResponse(BloqueioResponse Bloqueio, int SessoesMarcadas);

public sealed record AgendamentoPainelResponse(
    string Protocolo,
    StatusAgendamento Status,
    string Servico,
    string ProfissionalId,
    string Profissional,
    DateTime Inicio,
    DateTime Fim,
    Modalidade Modalidade,
    string NomePaciente,
    string Email,
    string Telefone,
    string? Mensagem);

public static class MapeamentoPainel
{
    public static BloqueioResponse ParaResposta(this Bloqueio b) =>
        new(b.Id, b.ProfissionalId, b.De, b.Ate, b.HoraInicio, b.HoraFim);

    public static AgendamentoPainelResponse ParaPainel(this Agendamento a) =>
        new(a.Protocolo, a.Status, a.Servico!.Nome, a.ProfissionalId, a.Profissional!.Nome,
            a.Inicio, a.Fim, a.Modalidade, a.NomePaciente, a.Email, a.Telefone, a.Mensagem);
}
