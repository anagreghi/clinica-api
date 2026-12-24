using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using NSec.Cryptography;

namespace ClinicaApi.Seguranca;

/// <summary>
/// Hash de senha com Argon2id (libsodium, pelo NSec), no formato PHC:
/// <c>$argon2id$v=19$m=19456,t=2,p=1$sal$hash</c>. Os parâmetros são os mínimos recomendados pela OWASP
/// (19 MiB de memória, 2 passagens, 1 linha).
/// </summary>
public static class HashDeSenha
{
    public const int MemoriaKiB = 19_456;
    public const int Passagens = 2;
    private const int Paralelismo = 1; // a libsodium só implementa 1
    private const int TamanhoDoSal = 16;
    private const int TamanhoDoHash = 32;
    private const string Prefixo = "$argon2id$v=19$";

    public static string Gerar(string senha)
    {
        var sal = RandomNumberGenerator.GetBytes(TamanhoDoSal);
        var hash = Derivar(senha, sal, MemoriaKiB, Passagens);
        return $"{Prefixo}m={MemoriaKiB},t={Passagens},p={Paralelismo}${B64(sal)}${B64(hash)}";
    }

    /// <summary>Confere a senha em tempo constante. Hash malformado nunca confere.</summary>
    public static bool Confere(string senha, string hashGuardado)
    {
        if (!hashGuardado.StartsWith(Prefixo, StringComparison.Ordinal)
            || !TentarLer(hashGuardado, out var memoria, out var passagens, out var sal, out var esperado))
            return false;
        return CryptographicOperations.FixedTimeEquals(Derivar(senha, sal, memoria, passagens), esperado);
    }

    private static byte[] Derivar(string senha, byte[] sal, int memoriaKiB, int passagens)
    {
        var algoritmo = PasswordBasedKeyDerivationAlgorithm.Argon2id(new Argon2Parameters
        {
            DegreeOfParallelism = Paralelismo,
            MemorySize = memoriaKiB,
            NumberOfPasses = passagens,
        });
        // NFKC: a mesma senha digitada em teclados diferentes vira os mesmos bytes (NIST SP 800-63B)
        var bytes = Encoding.UTF8.GetBytes(senha.Normalize(NormalizationForm.FormKC));
        try
        {
            return algoritmo.DeriveBytes(bytes, sal, TamanhoDoHash);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    private static bool TentarLer(string phc, out int memoria, out int passagens, out byte[] sal, out byte[] hash)
    {
        (memoria, passagens, sal, hash) = (0, 0, [], []);
        var partes = phc[Prefixo.Length..].Split('$');
        if (partes.Length != 3)
            return false;
        var parametros = partes[0].Split(',').Select(p => p.Split('=')).Where(p => p.Length == 2)
            .ToDictionary(p => p[0], p => int.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out var v) ? v : -1);
        // limites: um hash adulterado não pode pedir gigabytes de memória
        if (!parametros.TryGetValue("m", out memoria) || memoria is < 8_192 or > 262_144
            || !parametros.TryGetValue("t", out passagens) || passagens is < 1 or > 10
            || !parametros.TryGetValue("p", out var p) || p != Paralelismo)
            return false;
        try
        {
            sal = Convert.FromBase64String(Pad(partes[1]));
            hash = Convert.FromBase64String(Pad(partes[2]));
        }
        catch (FormatException)
        {
            return false;
        }
        return sal.Length >= 16 && hash.Length == TamanhoDoHash;
    }

    // PHC usa base64 sem o "=" do final
    private static string B64(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=');
    private static string Pad(string b64) => b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '=');
}
