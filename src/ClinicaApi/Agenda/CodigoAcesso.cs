using System.Security.Cryptography;
using System.Text;

namespace ClinicaApi.Agenda;

/// <summary>
/// Código que o paciente recebe ao agendar e usa para consultar ou cancelar.
/// Só o hash fica no banco; a comparação é em tempo constante.
/// </summary>
public static class CodigoAcesso
{
    public const string Header = "X-Codigo-Acesso";

    // sem 0/O, 1/I/L, para não confundir ao digitar
    internal const string Alfabeto = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    public static string Gerar() => RandomNumberGenerator.GetString(Alfabeto, 8);

    public static byte[] Hash(string codigo) =>
        SHA256.HashData(Encoding.UTF8.GetBytes(codigo.Trim().ToUpperInvariant()));

    public static bool Confere(string? codigo, byte[] hash) =>
        !string.IsNullOrWhiteSpace(codigo) && CryptographicOperations.FixedTimeEquals(Hash(codigo), hash);
}
