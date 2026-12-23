using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;

namespace ClinicaApi.Painel;

/// <summary>
/// Acesso da equipe ao painel: uma senha única (configuração Painel:Senha) troca por um token assinado
/// e com validade. Sem senha configurada, o painel fica desligado.
/// </summary>
public sealed class AcessoPainel(IConfiguration configuracao, IDataProtectionProvider protecao, TimeProvider relogio)
{
    public static readonly TimeSpan Validade = TimeSpan.FromHours(8);

    private readonly string? _senha = configuracao["Painel:Senha"];

    public bool Ligado => !string.IsNullOrWhiteSpace(_senha);

    public (string Token, DateTime ExpiraEmUtc)? Entrar(string? senha)
    {
        if (!Ligado || senha is null || !CryptographicOperations.FixedTimeEquals(Hash(senha), Hash(_senha!)))
            return null;

        var expira = relogio.GetUtcNow().UtcDateTime + Validade;
        return (Protetor().Protect(expira.Ticks.ToString(CultureInfo.InvariantCulture)), expira);
    }

    public bool TokenValido(string? authorization)
    {
        const string prefixo = "Bearer ";
        if (!Ligado || authorization is null || !authorization.StartsWith(prefixo, StringComparison.OrdinalIgnoreCase))
            return false;

        try
        {
            var ticks = Protetor().Unprotect(authorization[prefixo.Length..].Trim());
            return long.Parse(ticks, CultureInfo.InvariantCulture) > relogio.GetUtcNow().UtcDateTime.Ticks;
        }
        catch (Exception e) when (e is CryptographicException or FormatException)
        {
            return false;
        }
    }

    // a senha faz parte da chave: trocar a senha invalida os tokens já emitidos
    private IDataProtector Protetor() => protecao.CreateProtector("Painel", Convert.ToHexString(Hash(_senha!)));

    // compara hashes para que o tempo não dependa nem do tamanho da senha
    private static byte[] Hash(string texto) => SHA256.HashData(Encoding.UTF8.GetBytes(texto));
}
