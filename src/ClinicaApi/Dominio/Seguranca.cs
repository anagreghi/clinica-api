namespace ClinicaApi.Dominio;

/// <summary>
/// Passkey (WebAuthn/FIDO2) cadastrada por alguém da equipe. O servidor guarda só a chave pública: a privada nunca
/// sai do aparelho ou do gerenciador de senhas.
/// </summary>
public sealed class Passkey
{
    public int Id { get; set; }

    /// <summary>"adm" ou o id do profissional.</summary>
    public required string Usuario { get; set; }

    /// <summary>Nome dado por quem cadastrou, como "celular" ou "notebook".</summary>
    public required string Nome { get; set; }

    public required byte[] IdDaCredencial { get; set; }

    /// <summary>Identificador aleatório do usuário no WebAuthn ("user handle"): não é o nome nem o id do banco.</summary>
    public required byte[] IdDoUsuarioWebAuthn { get; set; }

    public required byte[] ChavePublica { get; set; }

    /// <summary>Contador de assinaturas do autenticador; se voltar para trás, a chave pode ter sido clonada.</summary>
    public uint Contador { get; set; }

    /// <summary>Como o navegador alcança o autenticador (internal, hybrid, usb...), separado por vírgula.</summary>
    public string? Transportes { get; set; }

    /// <summary>Verdadeiro quando a passkey tem cópia sincronizada na nuvem do fabricante.</summary>
    public bool Sincronizada { get; set; }

    public DateTime CriadaEmUtc { get; set; }
    public DateTime? UsadaEmUtc { get; set; }
}

/// <summary>
/// Registro só-inclusão de um evento de segurança. Cada registro guarda o hash do anterior, então apagar ou alterar
/// um deles quebra a corrente. Nunca guarda senha, token, nem nome, telefone ou e-mail de paciente.
/// </summary>
public sealed class EventoDeSeguranca
{
    public long Id { get; set; }

    /// <summary>Posição na corrente, começando em 1, sem buracos.</summary>
    public long Sequencia { get; set; }

    public DateTime OcorridoEmUtc { get; set; }
    public required string Tipo { get; set; }

    /// <summary>"adm" ou o id do profissional; vazio quando o usuário digitado não existe.</summary>
    public string? Usuario { get; set; }

    public string? Ip { get; set; }
    public string? Detalhe { get; set; }

    /// <summary>SHA-256 (hex) do registro anterior; zeros no primeiro.</summary>
    public required string HashAnterior { get; set; }

    /// <summary>SHA-256 (hex) de <see cref="HashAnterior"/> mais o conteúdo canônico deste registro.</summary>
    public required string Hash { get; set; }
}
