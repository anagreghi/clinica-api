using System.Net;
using System.Net.Sockets;

namespace ClinicaApi.Protecao;

/// <summary>Identifica o visitante pelo endereço de rede, para os limites de uso e o registro de segurança.</summary>
public sealed class Visitante(IConfiguration configuracao)
{
    /// <summary>
    /// IP de quem fez o pedido. Atrás de um proxy todos chegam com o IP dele; Proxy:HeaderIp diz em que header vem o
    /// IP do visitante. Só configure um header que o próprio proxy sobrescreva, senão o visitante pode forjá-lo.
    /// O que não for um IP válido é ignorado, para não entrar texto qualquer nas contagens nem no registro.
    /// </summary>
    public IPAddress? Ip(HttpContext ctx)
    {
        var ip = configuracao["Proxy:HeaderIp"] is { Length: > 0 } header
            && IPAddress.TryParse(ctx.Request.Headers[header].FirstOrDefault(), out var informado)
                ? informado
                : ctx.Connection.RemoteIpAddress;
        return ip is { IsIPv4MappedToIPv6: true } ? ip.MapToIPv4() : ip;
    }

    /// <summary>Chave dos limites de uso: o IP, ou a rede /64 em IPv6.</summary>
    public string Chave(HttpContext ctx) => Ip(ctx) is { } ip ? Rede(ip) : "desconhecido";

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
