using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ClinicaApi.Seguranca;

/// <summary>Cabeçalhos de segurança em todas as respostas da API.</summary>
public static partial class CabecalhosDeSeguranca
{
    /// <summary>A API só devolve JSON: nada pode ser carregado nem exibido dentro de outra página.</summary>
    public const string CspDaApi = "default-src 'none'; frame-ancestors 'none'";

    /// <summary>Desliga todos os recursos do navegador: nenhuma resposta da API precisa deles.</summary>
    public const string PermissoesDoNavegador =
        "accelerometer=(), autoplay=(), camera=(), display-capture=(), fullscreen=(), geolocation=(), gyroscope=(), " +
        "magnetometer=(), microphone=(), midi=(), payment=(), usb=(), serial=(), hid=(), bluetooth=(), " +
        "browsing-topics=(), publickey-credentials-create=(), publickey-credentials-get=()";

    /// <summary>Um ano; o navegador passa a recusar HTTP para este endereço.</summary>
    public const string Hsts = "max-age=31536000; includeSubDomains";

    /// <summary>
    /// CSP da documentação (Scalar). O único script inline (a configuração da página) entra pelo hash SHA-256, calculado
    /// sobre o HTML servido; nada de <c>'unsafe-inline'</c> em script. Em estilo, <c>'unsafe-inline'</c> é necessário
    /// porque o Scalar injeta o próprio CSS em elementos &lt;style&gt; criados pelo JavaScript; estilo não executa código.
    /// </summary>
    public static string CspDaDocumentacao(IEnumerable<string> hashesDeScript) =>
        "default-src 'none'; " +
        $"script-src 'self'{string.Concat(hashesDeScript.Select(h => $" 'sha256-{h}'"))}; " +
        "style-src 'self' 'unsafe-inline'; " +
        "img-src 'self' data: blob:; " +
        "font-src 'self' data:; " +
        "connect-src 'self'; " +
        "object-src 'none'; " +
        "base-uri 'none'; " +
        "form-action 'none'; " +
        "frame-ancestors 'none'";

    public static void UsarCabecalhosDeSeguranca(this WebApplication app)
    {
        // em desenvolvimento o endereço é http://localhost; o HSTS faria o navegador exigir HTTPS nele para sempre
        var comHsts = !app.Environment.IsDevelopment();
        app.Use(async (ctx, proximo) =>
        {
            var caminho = ctx.Request.Path;
            var documentacao = caminho.StartsWithSegments("/docs");
            var csp = documentacao ? CspDaDocumentacao([]) : CspDaApi;

            // na hora de enviar: o tratamento de erro limpa os cabeçalhos, e a resposta de erro também precisa deles
            ctx.Response.OnStarting(() =>
            {
                var headers = ctx.Response.Headers;
                if (comHsts)
                    headers.StrictTransportSecurity = Hsts;
                headers.XContentTypeOptions = "nosniff";
                headers.XFrameOptions = "DENY"; // navegadores antigos, que não conhecem frame-ancestors
                headers["Referrer-Policy"] = "no-referrer";
                headers["Permissions-Policy"] = PermissoesDoNavegador;
                headers["Cross-Origin-Opener-Policy"] = "same-origin";
                headers.ContentSecurityPolicy = csp;
                // dados pessoais, tokens e códigos de acesso: nada fica guardado em cache do navegador ou de proxy
                if (caminho.StartsWithSegments("/api/painel") || caminho.StartsWithSegments("/api/agendamentos"))
                    headers.CacheControl = "no-store";
                return Task.CompletedTask;
            });

            // na página da documentação, lê o HTML servido e libera só os scripts inline que estão nele
            if (!documentacao || (Path.HasExtension(caminho.Value) && !caminho.Value!.EndsWith(".html", StringComparison.OrdinalIgnoreCase)))
            {
                await proximo(ctx);
                return;
            }

            var original = ctx.Response.Body;
            using var buffer = new MemoryStream();
            ctx.Response.Body = buffer;
            try
            {
                await proximo(ctx);
            }
            finally
            {
                ctx.Response.Body = original;
            }
            if (ctx.Response.ContentType?.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) == true)
                csp = CspDaDocumentacao(HashesDeScriptsInline(Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length)));
            buffer.Position = 0;
            await buffer.CopyToAsync(original, ctx.RequestAborted);
        });
    }

    /// <summary>SHA-256 (base64) do conteúdo de cada &lt;script&gt; sem <c>src</c>, como a CSP exige.</summary>
    public static List<string> HashesDeScriptsInline(string html) =>
        [.. ScriptInline().Matches(html).Select(m => Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(m.Groups[1].Value))))];

    [GeneratedRegex(@"<script(?![^>]*\bsrc\s*=)[^>]*>([\s\S]*?)</script>", RegexOptions.IgnoreCase)]
    private static partial Regex ScriptInline();
}
