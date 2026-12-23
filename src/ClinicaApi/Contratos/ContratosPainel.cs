using System.ComponentModel.DataAnnotations;
using ClinicaApi.Dominio;

namespace ClinicaApi.Contratos;

public sealed class LoginRequest
{
    /// <summary>"adm" ou o id do profissional. Sem valor, vale "adm".</summary>
    [StringLength(50)]
    public string? Usuario { get; set; }

    [Required(ErrorMessage = "Informe a senha.")]
    [StringLength(200)]
    public string? Senha { get; set; }
}

public sealed record LoginResponse(string Token, DateTime ExpiraEmUtc, string? ProfissionalId);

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
    public static AgendamentoPainelResponse ParaPainel(this Agendamento a) =>
        new(a.Protocolo, a.Status, a.Servico!.Nome, a.ProfissionalId, a.Profissional!.Nome,
            a.Inicio, a.Fim, a.Modalidade, a.NomePaciente, a.Email, a.Telefone, a.Mensagem);
}
