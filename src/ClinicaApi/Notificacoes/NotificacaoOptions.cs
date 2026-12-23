namespace ClinicaApi.Notificacoes;

/// <summary>Aviso por e-mail ao profissional. Sem chave, remetente ou destino, o aviso fica desligado.</summary>
public sealed class NotificacaoOptions
{
    /// <summary>Chave da API da Brevo. Vem de variável de ambiente, nunca do repositório.</summary>
    public string? ApiKey { get; set; }

    /// <summary>Endereço verificado na Brevo.</summary>
    public string? Remetente { get; set; }

    /// <summary>E-mail de cada profissional, pelo id (marina, rafael, beatriz).</summary>
    public Dictionary<string, string> Emails { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Usado quando o profissional não tem e-mail próprio configurado.</summary>
    public string? EmailPadrao { get; set; }

    public string? UrlPainel { get; set; }

    public string? DestinoDe(string profissionalId) =>
        Emails.TryGetValue(profissionalId, out var email) && !string.IsNullOrWhiteSpace(email) ? email
        : string.IsNullOrWhiteSpace(EmailPadrao) ? null : EmailPadrao;
}
