namespace ClinicaApi.Seguranca;

public static class Visitante
{
    /// <summary>
    /// IP de quem fez o pedido. Atrás de um proxy todos chegam com o IP dele; Proxy:HeaderIp diz em que header vem o
    /// IP do visitante. Só configure um header que o próprio proxy sobrescreva, senão o visitante pode forjá-lo.
    /// </summary>
    public static string Ip(HttpContext ctx)
    {
        var header = ctx.RequestServices.GetRequiredService<IConfiguration>()["Proxy:HeaderIp"];
        return header is { Length: > 0 } && ctx.Request.Headers[header].FirstOrDefault() is { Length: > 0 } ip
            ? ip
            : ctx.Connection.RemoteIpAddress?.ToString() ?? "desconhecido";
    }
}
