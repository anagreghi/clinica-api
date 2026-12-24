using System.Security.Cryptography;
using System.Text;

namespace ClinicaApi.Seguranca;

/// <summary>Confere se uma senha já apareceu em vazamentos conhecidos.</summary>
public interface IVerificadorDeSenhaVazada
{
    /// <returns>Verdadeiro só quando há certeza de que a senha vazou. Se o serviço não responder, falso.</returns>
    Task<bool> EstaVazadaAsync(string senha, CancellationToken ct);
}

/// <summary>
/// Consulta a API de faixa do Have I Been Pwned (k-anonymity): só os 5 primeiros caracteres hexadecimais do SHA-1
/// da senha saem do servidor; a comparação do resto é feita aqui. Com <c>Add-Padding</c>, o tamanho da resposta
/// também não revela a faixa. Se a API cair ou demorar mais de 3 segundos, a senha segue valendo e fica um aviso no log.
/// </summary>
public sealed class VerificadorHaveIBeenPwned(HttpClient http, ILogger<VerificadorHaveIBeenPwned> log) : IVerificadorDeSenhaVazada
{
    public static readonly Uri Endereco = new("https://api.pwnedpasswords.com/");
    public static readonly TimeSpan Espera = TimeSpan.FromSeconds(3);

    public async Task<bool> EstaVazadaAsync(string senha, CancellationToken ct)
    {
        // SHA-1 aqui não protege nada: é só o formato da consulta do Have I Been Pwned
        var sha1 = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(senha)));
        var (prefixo, resto) = (sha1[..5], sha1[5..]);
        try
        {
            using var pedido = new HttpRequestMessage(HttpMethod.Get, $"range/{prefixo}");
            pedido.Headers.Add("Add-Padding", "true");
            using var resposta = await http.SendAsync(pedido, ct);
            resposta.EnsureSuccessStatusCode();
            var corpo = await resposta.Content.ReadAsStringAsync(ct);
            foreach (var linha in corpo.Split('\n'))
            {
                // formato "SUFIXO:CONTAGEM"; as linhas de enchimento têm contagem 0
                var partes = linha.Trim().Split(':');
                if (partes.Length == 2 && partes[0].Equals(resto, StringComparison.OrdinalIgnoreCase)
                    && int.TryParse(partes[1], out var vezes) && vezes > 0)
                    return true;
            }
            return false;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            log.LogWarning("Não foi possível consultar senhas vazadas ({Erro}). A senha foi aceita sem essa conferência.", e.GetType().Name);
            return false;
        }
    }
}
