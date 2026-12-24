using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using ClinicaApi.Seguranca;

namespace ClinicaApi.Tests;

public sealed partial class CabecalhosTests : IDisposable
{
    private readonly Equipe _equipe = new();

    public void Dispose() => _equipe.Dispose();

    private HttpClient Cliente() => _equipe.App.CreateClient(new() { BaseAddress = new Uri("https://acolher-api.exemplo"), AllowAutoRedirect = false });

    private static string Um(HttpResponseMessage resposta, string nome) =>
        resposta.Headers.TryGetValues(nome, out var valores) ? Assert.Single(valores)
        : Assert.Single(resposta.Content.Headers.GetValues(nome));

    [Theory]
    [InlineData("/api/servicos", HttpStatusCode.OK)]
    [InlineData("/api/painel/agendamentos", HttpStatusCode.Unauthorized)]
    [InlineData("/api/nao-existe", HttpStatusCode.NotFound)]
    [InlineData("/health", HttpStatusCode.OK)]
    [InlineData("/openapi/v1.json", HttpStatusCode.OK)]
    [InlineData("/", HttpStatusCode.Redirect)]
    [InlineData("/docs/", HttpStatusCode.OK)]
    [InlineData("/docs/scalar.js", HttpStatusCode.OK)]
    public async Task Toda_resposta_tem_os_cabecalhos_de_seguranca(string rota, HttpStatusCode esperado)
    {
        var resposta = await Cliente().GetAsync(rota);
        Assert.Equal(esperado, resposta.StatusCode);

        Assert.Equal("max-age=31536000; includeSubDomains", Um(resposta, "Strict-Transport-Security"));
        Assert.Equal("nosniff", Um(resposta, "X-Content-Type-Options"));
        Assert.Equal("no-referrer", Um(resposta, "Referrer-Policy"));
        Assert.Equal("DENY", Um(resposta, "X-Frame-Options"));
        Assert.Equal("same-origin", Um(resposta, "Cross-Origin-Opener-Policy"));
        var permissoes = Um(resposta, "Permissions-Policy");
        Assert.Contains("camera=()", permissoes);
        Assert.Contains("geolocation=()", permissoes);
        Assert.Contains("publickey-credentials-get=()", permissoes);
        var csp = Um(resposta, "Content-Security-Policy");
        Assert.Contains("frame-ancestors 'none'", csp);
        Assert.StartsWith("default-src 'none'", csp);
    }

    [Theory]
    [InlineData("/api/servicos")]
    [InlineData("/api/painel/agendamentos")]
    public async Task Rotas_da_api_tem_csp_que_nao_carrega_nada(string rota) =>
        Assert.Equal(CabecalhosDeSeguranca.CspDaApi, Um(await Cliente().GetAsync(rota), "Content-Security-Policy"));

    [Fact]
    public async Task Painel_nao_fica_em_cache_nem_na_resposta_de_erro()
    {
        var resposta = await Cliente().GetAsync("/api/painel/agendamentos");
        Assert.Equal(HttpStatusCode.Unauthorized, resposta.StatusCode);
        Assert.Contains("no-store", resposta.Headers.CacheControl!.ToString());
    }

    [Fact]
    public async Task Documentacao_libera_so_o_script_inline_servido_pelo_hash()
    {
        var resposta = await Cliente().GetAsync("/docs/");
        var html = await resposta.Content.ReadAsStringAsync();
        var csp = Um(resposta, "Content-Security-Policy");
        var scriptSrc = Diretiva(csp, "script-src");

        var inline = ScriptInline().Matches(html).Select(m => m.Groups[1].Value).ToList();
        Assert.NotEmpty(inline); // a configuração do Scalar
        foreach (var script in inline)
            Assert.Contains($"'sha256-{Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(script)))}'", scriptSrc);
        Assert.StartsWith("'self'", scriptSrc);
        Assert.DoesNotContain("unsafe-inline", scriptSrc);
        Assert.DoesNotContain("unsafe-eval", csp);
        Assert.Contains("object-src 'none'", csp);
        Assert.Contains("base-uri 'none'", csp);
        Assert.Contains("connect-src 'self'", csp);

        // tudo o que a página carrega vem da própria API
        foreach (Match endereco in Endereco().Matches(html))
            Assert.DoesNotContain("//", endereco.Groups[1].Value);
    }

    [Fact]
    public void Hash_muda_se_o_script_mudar()
    {
        var hashes = CabecalhosDeSeguranca.HashesDeScriptsInline("<script type=\"module\">a()</script><script src=\"x.js\"></script>");
        Assert.Equal(Convert.ToBase64String(SHA256.HashData("a()"u8)), Assert.Single(hashes));
        Assert.NotEqual(hashes, CabecalhosDeSeguranca.HashesDeScriptsInline("<script>b()</script>"));
    }

    [Fact]
    public async Task Cors_so_libera_as_origens_configuradas()
    {
        async Task<HttpResponseMessage> PreflightAsync(string origem)
        {
            using var pedido = new HttpRequestMessage(HttpMethod.Options, "/api/painel/login");
            pedido.Headers.Add("Origin", origem);
            pedido.Headers.Add("Access-Control-Request-Method", "POST");
            pedido.Headers.Add("Access-Control-Request-Headers", "content-type");
            return await Cliente().SendAsync(pedido);
        }

        Assert.False((await PreflightAsync("https://site-malicioso.exemplo")).Headers.Contains("Access-Control-Allow-Origin"));
        Assert.Equal("http://localhost:5288", Um(await PreflightAsync("http://localhost:5288"), "Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task Erro_nao_mostra_detalhe_interno()
    {
        var corpo = await (await Cliente().GetAsync("/api/painel/agendamentos")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("Exception", corpo);
        Assert.DoesNotContain("at ClinicaApi", corpo);
    }

    private static string Diretiva(string csp, string nome) =>
        csp.Split(';').Select(d => d.Trim()).Single(d => d.StartsWith(nome + " ", StringComparison.Ordinal))[(nome.Length + 1)..];

    [GeneratedRegex(@"<script(?![^>]*\bsrc\s*=)[^>]*>([\s\S]*?)</script>", RegexOptions.IgnoreCase)]
    private static partial Regex ScriptInline();

    [GeneratedRegex("(?:src|href)=\"([^\"]*)\"", RegexOptions.IgnoreCase)]
    private static partial Regex Endereco();
}
