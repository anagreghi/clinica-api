using System.Net;
using System.Net.Sockets;

namespace ClinicaApi.Protecao;

/// <summary>Identifica o visitante pelo endereço de rede, para os limites de uso.</summary>
public sealed class Visitante(IConfiguration configuracao)
{
    // atrás de um proxy todos chegam com o IP dele; Proxy:HeaderIp diz em que header vem o IP do visitante.
    // Só configure um header que o próprio proxy sobrescreva, senão o visitante pode forjá-lo.
    public string Chave(HttpContext ctx)
    {
        var ip = configuracao["Proxy:HeaderIp"] is { Length: > 0 } header
            && IPAddress.TryParse(ctx.Request.Headers[header].FirstOrDefault(), out var informado)
                ? informado
                : ctx.Connection.RemoteIpAddress;
        return ip is null ? "desconhecido" : Rede(ip);
    }

    // em IPv6 cada conexão recebe um bloco /64 inteiro: contar por endereço não limitaria nada
    public static string Rede(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6)
            ip = ip.MapToIPv4();
        if (ip.AddressFamily != AddressFamily.InterNetworkV6)
            return ip.ToString();
        var bytes = ip.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return $"{new IPAddress(bytes)}/64";
    }
}
