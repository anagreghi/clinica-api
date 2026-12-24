using System.Net;
using ClinicaApi.Protecao;
using Microsoft.AspNetCore.Hosting;

namespace ClinicaApi.Tests;

/// <summary>Bloqueio por usuário depois de 10 senhas erradas, e o limite por IP que já existia.</summary>
public sealed class BloqueioDeAcessoTests : IDisposable
{
    private readonly Equipe _equipe = new();

    public void Dispose() => _equipe.Dispose();

    private static string Errada() => Equipe.Gerar("errada");

    /// <summary>Status, título e texto: o que quem tenta de fora consegue comparar.</summary>
    private static async Task<string> RespostaAsync(HttpResponseMessage resposta)
    {
        var problema = await resposta.ProblemaAsync();
        return $"{(int)resposta.StatusCode}|{problema.Title}|{problema.Detail}";
    }

    private async Task<List<string>> ErrarAsync(HttpClient http, string usuario, int vezes)
    {
        var respostas = new List<string>();
        for (var i = 0; i < vezes; i++)
            respostas.Add(await RespostaAsync(await http.LoginAsync(usuario, Errada())));
        return respostas;
    }

    [Fact]
    public async Task Dez_erros_bloqueiam_a_senha_do_usuario_por_15_minutos()
    {
        using var http = _equipe.NovoAparelho();

        var respostas = await ErrarAsync(http, "marina", ProtecaoLogin.MaximoDeErros);
        Assert.All(respostas[..^1], r => Assert.StartsWith("401|", r));
        Assert.StartsWith("429|", respostas[^1]);

        // bloqueado: nem a senha certa entra
        Assert.Equal(HttpStatusCode.TooManyRequests, (await http.LoginAsync("marina", _equipe.Senhas["marina"])).StatusCode);
        // outro usuário, do mesmo IP, continua entrando
        Assert.Equal(HttpStatusCode.OK, (await http.LoginAsync("rafael", _equipe.Senhas["rafael"])).StatusCode);

        _equipe.Api.Relogio.Advance(ProtecaoLogin.TempoDeBloqueio);
        Assert.Equal(HttpStatusCode.OK, (await http.LoginAsync("marina", _equipe.Senhas["marina"])).StatusCode);
    }

    [Fact]
    public async Task Usuario_inexistente_recebe_as_mesmas_respostas()
    {
        using var http = _equipe.NovoAparelho();

        var existente = await ErrarAsync(http, "marina", ProtecaoLogin.MaximoDeErros + 1);
        var inexistente = await ErrarAsync(http, "ninguem", ProtecaoLogin.MaximoDeErros + 1);

        Assert.Equal(existente, inexistente);
        Assert.StartsWith("429|", inexistente[^1]);
    }

    [Fact]
    public async Task So_contam_os_erros_dos_ultimos_15_minutos()
    {
        using var http = _equipe.NovoAparelho();
        await ErrarAsync(http, "marina", ProtecaoLogin.MaximoDeErros - 1);
        _equipe.Api.Relogio.Advance(ProtecaoLogin.Janela);

        Assert.StartsWith("401|", Assert.Single(await ErrarAsync(http, "marina", 1)));
        Assert.Equal(HttpStatusCode.OK, (await http.LoginAsync("marina", _equipe.Senhas["marina"])).StatusCode);
    }

    [Fact]
    public async Task Senha_certa_nao_apaga_os_erros_anteriores()
    {
        // senão quem tenta adivinhar ganharia a contagem de volta toda vez que a dona da conta entrasse
        using var http = _equipe.NovoAparelho();
        await ErrarAsync(http, "marina", ProtecaoLogin.MaximoDeErros - 1);
        Assert.Equal(HttpStatusCode.OK, (await http.LoginAsync("marina", _equipe.Senhas["marina"])).StatusCode);
        Assert.StartsWith("429|", Assert.Single(await ErrarAsync(http, "marina", 1)));
    }

    [Fact]
    public async Task Tentativas_simultaneas_nao_passam_do_limite()
    {
        using var http = _equipe.NovoAparelho();
        var respostas = await Task.WhenAll(Enumerable.Range(0, 3 * ProtecaoLogin.MaximoDeErros)
            .Select(_ => http.LoginAsync("marina", Errada())));

        // cada tentativa é contada antes de a senha ser conferida: no máximo 9 chegam a ser avaliadas como erro
        Assert.InRange(respostas.Count(r => r.StatusCode == HttpStatusCode.Unauthorized), 0, ProtecaoLogin.MaximoDeErros - 1);
        Assert.All(respostas, r => Assert.Contains(r.StatusCode, new[] { HttpStatusCode.Unauthorized, HttpStatusCode.TooManyRequests }));
        Assert.Equal(HttpStatusCode.TooManyRequests, (await http.LoginAsync("marina", _equipe.Senhas["marina"])).StatusCode);
    }

    [Fact]
    public async Task Erros_na_reautenticacao_tambem_contam()
    {
        using var http = _equipe.NovoAparelho();
        await http.EntrarAsync(_equipe, "marina");
        for (var i = 0; i < ProtecaoLogin.MaximoDeErros - 1; i++)
            Assert.Equal(HttpStatusCode.BadRequest, (await http.ReautenticarAsync(Errada())).StatusCode);

        Assert.Equal(HttpStatusCode.TooManyRequests, (await http.ReautenticarAsync(Errada())).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await http.ReautenticarAsync(_equipe.Senhas["marina"])).StatusCode);
    }

    [Fact]
    public async Task Limite_por_ip_continua_valendo()
    {
        using var equipe = new Equipe(b => b.UseSetting("Painel:TentativasPorMinuto", "5"));
        using var http = equipe.NovoAparelho();
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await http.LoginAsync("ninguem" + i, Errada())).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await http.LoginAsync("adm", equipe.Senhas["adm"])).StatusCode);
    }
}
