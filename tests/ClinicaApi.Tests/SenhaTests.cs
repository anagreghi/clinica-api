using System.Net;
using System.Security.Cryptography;
using System.Text;
using ClinicaApi.Seguranca;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace ClinicaApi.Tests;

public sealed class SenhaTests
{
    [Fact]
    public async Task Senha_curta_ou_longa_demais_e_desligada_com_aviso_sem_mostrar_a_senha()
    {
        // 14 caracteres: uma a menos que o mínimo
        var curta = Guid.NewGuid().ToString("N")[..14];
        var longa = new string('x', 129) + Guid.NewGuid().ToString("N");
        using var equipe = new Equipe(b => b
            .UseSetting("Painel:Senhas:marina", curta)
            .UseSetting("Painel:Senhas:beatriz", longa));
        using var http = equipe.NovoAparelho();

        Assert.Equal(HttpStatusCode.Unauthorized, (await http.LoginAsync("marina", curta)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await http.LoginAsync("beatriz", longa)).StatusCode); // passa do máximo
        Assert.Equal(HttpStatusCode.OK, (await http.LoginAsync("rafael", equipe.Senhas["rafael"])).StatusCode);

        var avisos = equipe.Logs.Linhas.Where(l => l.Nivel == LogLevel.Warning).Select(l => l.Texto).ToList();
        Assert.Contains(avisos, a => a.Contains("marina") && a.Contains("15"));
        Assert.Contains(avisos, a => a.Contains("beatriz") && a.Contains("128"));
        Assert.DoesNotContain(curta, equipe.Logs.Tudo);
        Assert.DoesNotContain(longa, equipe.Logs.Tudo);
    }

    [Fact]
    public async Task Senha_vazada_e_desligada_na_subida_e_as_outras_continuam()
    {
        using var equipe = new Equipe(b => b.UseSetting("Painel:Senhas:marina", VazadasDeTeste.SenhaVazada));
        using var http = equipe.NovoAparelho();

        Assert.Equal(HttpStatusCode.Unauthorized, (await http.LoginAsync("marina", VazadasDeTeste.SenhaVazada)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.LoginAsync("adm", equipe.Senhas["adm"])).StatusCode);

        // todas as senhas configuradas passaram pela conferência
        Assert.Contains(VazadasDeTeste.SenhaVazada, equipe.Api.Vazadas.Consultadas);
        Assert.Contains(equipe.Senhas["adm"], equipe.Api.Vazadas.Consultadas);
        Assert.Contains(equipe.Senhas["rafael"], equipe.Api.Vazadas.Consultadas);
        Assert.Contains(equipe.Logs.Linhas, l => l.Nivel == LogLevel.Warning && l.Texto.Contains("marina") && l.Texto.Contains("vazamentos"));
        Assert.DoesNotContain(VazadasDeTeste.SenhaVazada, equipe.Logs.Tudo);
    }

    [Fact]
    public async Task Sem_regra_de_composicao_15_letras_minusculas_valem()
    {
        var soLetras = RandomNumberGenerator.GetString("abcdefghijklmnopqrstuvwxyz", 15);
        using var equipe = new Equipe(b => b.UseSetting("Painel:Senhas:marina", soLetras));
        using var http = equipe.NovoAparelho();
        Assert.Equal(HttpStatusCode.OK, (await http.LoginAsync("marina", soLetras)).StatusCode);
    }

    // ---- verificador do Have I Been Pwned, com servidor simulado (a API real não é chamada nos testes) ----

    private sealed class HibpFalso(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Pedidos { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage pedido, CancellationToken ct)
        {
            Pedidos.Add(pedido);
            return Task.FromResult(responder(pedido));
        }
    }

    private static VerificadorHaveIBeenPwned Verificador(HttpMessageHandler servidor) =>
        new(new HttpClient(servidor) { BaseAddress = VerificadorHaveIBeenPwned.Endereco }, NullLogger<VerificadorHaveIBeenPwned>.Instance);

    private static string Sha1(string senha) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(senha)));

    [Fact]
    public async Task Hibp_recebe_so_os_5_primeiros_caracteres_do_sha1_com_enchimento()
    {
        var senha = Equipe.Gerar("consulta");
        var sha1 = Sha1(senha);
        var servidor = new HibpFalso(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            // a linha da senha com contagem 0 é enchimento, não vazamento
            Content = new StringContent($"0018A45C4D1DEF81644B54AB7F969B88D65:3\r\n{sha1[5..]}:0\r\n"),
        });

        Assert.False(await Verificador(servidor).EstaVazadaAsync(senha, CancellationToken.None));

        var pedido = Assert.Single(servidor.Pedidos);
        Assert.Equal($"https://api.pwnedpasswords.com/range/{sha1[..5]}", pedido.RequestUri!.ToString());
        Assert.DoesNotContain(sha1[5..], pedido.RequestUri.ToString());
        Assert.Equal("true", pedido.Headers.GetValues("Add-Padding").Single());
    }

    [Fact]
    public async Task Hibp_encontra_a_senha_vazada_pelo_resto_do_hash()
    {
        var senha = Equipe.Gerar("vazou");
        var servidor = new HibpFalso(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent($"0018A45C4D1DEF81644B54AB7F969B88D65:3\r\n{Sha1(senha)[5..].ToLowerInvariant()}:42\r\n"),
        });
        Assert.True(await Verificador(servidor).EstaVazadaAsync(senha, CancellationToken.None));
    }

    [Theory]
    [InlineData("rede")]
    [InlineData("demora")]
    [InlineData("erro")]
    public async Task Hibp_fora_do_ar_nao_bloqueia_a_senha(string falha)
    {
        var servidor = new HibpFalso(_ => falha switch
        {
            "rede" => throw new HttpRequestException("sem rede"),
            "demora" => throw new TaskCanceledException("passou de 3 s"),
            _ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
        });
        Assert.False(await Verificador(servidor).EstaVazadaAsync(Equipe.Gerar("qualquer"), CancellationToken.None));
    }

    [Fact]
    public void Hash_argon2id_confere_so_a_senha_certa_e_nao_guarda_a_senha()
    {
        var senha = Equipe.Gerar("argon");
        var hash = HashDeSenha.Gerar(senha);

        Assert.StartsWith("$argon2id$v=19$m=19456,t=2,p=1$", hash);
        Assert.DoesNotContain(senha, hash);
        Assert.NotEqual(hash, HashDeSenha.Gerar(senha)); // sal aleatório
        Assert.True(HashDeSenha.Confere(senha, hash));
        Assert.False(HashDeSenha.Confere(senha + "x", hash));
        Assert.False(HashDeSenha.Confere(senha, "$argon2id$v=19$m=999999999,t=2,p=1$AAAA$AAAA"));
    }
}
