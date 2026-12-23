using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;

namespace ClinicaApi.Painel;

/// <summary>Quem entrou no painel. Sem profissional é a administração, que vê a agenda de todos.</summary>
public sealed record UsuarioPainel(string Usuario, string? ProfissionalId)
{
    public bool Administrador => ProfissionalId is null;
}

/// <summary>
/// Acesso da equipe ao painel. A administração usa Painel:Senha e cada profissional usa Painel:Senhas:{id}.
/// A senha troca por um token assinado e com validade. Quem não tem senha configurada não entra.
/// </summary>
public sealed class AcessoPainel(IConfiguration configuracao, IDataProtectionProvider protecao, TimeProvider relogio)
{
    public const string Administracao = "adm";
    public static readonly TimeSpan Validade = TimeSpan.FromHours(8);

    /// <param name="usuario">"adm" ou o id do profissional. Vazio vale como "adm".</param>
    public (string Token, DateTime ExpiraEmUtc, UsuarioPainel Usuario)? Entrar(string? usuario, string? senha)
    {
        var quem = Identificar(usuario);
        if (SenhaDe(quem) is not { } correta || senha is null
            || !CryptographicOperations.FixedTimeEquals(Hash(senha), Hash(correta)))
            return null;

        var expira = relogio.GetUtcNow().UtcDateTime + Validade;
        var assinado = Protetor(quem, correta).Protect(expira.Ticks.ToString(CultureInfo.InvariantCulture));
        return ($"{quem.Usuario}.{assinado}", expira, quem);
    }

    /// <returns>Quem é o dono do token, ou null se ele for inválido ou estiver vencido.</returns>
    public UsuarioPainel? Validar(string? authorization)
    {
        const string prefixo = "Bearer ";
        if (authorization is null || !authorization.StartsWith(prefixo, StringComparison.OrdinalIgnoreCase))
            return null;

        var partes = authorization[prefixo.Length..].Trim().Split('.', 2);
        if (partes.Length != 2)
            return null;
        var quem = Identificar(partes[0]);
        if (SenhaDe(quem) is not { } senha)
            return null;

        try
        {
            var ticks = Protetor(quem, senha).Unprotect(partes[1]);
            return long.Parse(ticks, CultureInfo.InvariantCulture) > relogio.GetUtcNow().UtcDateTime.Ticks ? quem : null;
        }
        catch (Exception e) when (e is CryptographicException or FormatException)
        {
            return null;
        }
    }

    private static UsuarioPainel Identificar(string? usuario)
    {
        var id = string.IsNullOrWhiteSpace(usuario) ? Administracao : usuario.Trim().ToLowerInvariant();
        return new UsuarioPainel(id, id == Administracao ? null : id);
    }

    private string? SenhaDe(UsuarioPainel quem)
    {
        var senha = configuracao[quem.Administrador ? "Painel:Senha" : $"Painel:Senhas:{quem.ProfissionalId}"];
        return string.IsNullOrWhiteSpace(senha) ? null : senha;
    }

    // usuário e senha fazem parte da chave: trocar o usuário no token ou mudar a senha invalida o token
    private IDataProtector Protetor(UsuarioPainel quem, string senha) =>
        protecao.CreateProtector("Painel", quem.Usuario, Convert.ToHexString(Hash(senha)));

    // compara hashes para que o tempo não dependa nem do tamanho da senha
    private static byte[] Hash(string texto) => SHA256.HashData(Encoding.UTF8.GetBytes(texto));
}
