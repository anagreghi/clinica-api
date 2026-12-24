using System.Net;
using System.Net.Http.Json;
using ClinicaApi.Contratos;
using ClinicaApi.Painel;
using Microsoft.Extensions.DependencyInjection;

namespace ClinicaApi.Tests;

public sealed class SessaoTests : IDisposable
{
    private const string Agenda = "/api/painel/agendamentos";

    private readonly Equipe _equipe = new();

    public void Dispose() => _equipe.Dispose();

    private void Avancar(TimeSpan tempo) => _equipe.Api.Relogio.Advance(tempo);

    private int Ativas(string usuario) => _equipe.App.Services.GetRequiredService<SessoesDoPainel>().Ativas(usuario);

    [Fact]
    public async Task Token_e_aleatorio_de_256_bits_e_muda_a_cada_entrada()
    {
        using var http = _equipe.NovoAparelho();
        var primeiro = await http.EntrarAsync(_equipe, "marina");
        var segundo = await http.EntrarAsync(_equipe, "marina");

        Assert.NotEqual(primeiro.Token, segundo.Token);
        Assert.Equal(32, Convert.FromBase64String(primeiro.Token.Replace('-', '+').Replace('_', '/') + "=").Length);
        Assert.Equal(MetodosDeEntrada.Senha, primeiro.Metodo);
        Assert.Equal(ApiFactory.Inicio.UtcDateTime + SessoesDoPainel.DuracaoMaxima, primeiro.ExpiraEmUtc);
    }

    [Fact]
    public async Task Vence_com_15_minutos_parado_e_o_uso_renova()
    {
        using var http = _equipe.NovoAparelho();
        await http.EntrarAsync(_equipe, "marina");

        Avancar(TimeSpan.FromMinutes(14));
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync(Agenda)).StatusCode);
        Avancar(TimeSpan.FromMinutes(14)); // 28 min desde a entrada, 14 desde o último uso
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync(Agenda)).StatusCode);

        Avancar(SessoesDoPainel.TempoOcioso);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync(Agenda)).StatusCode);
        Assert.Equal(0, Ativas("marina"));
    }

    [Fact]
    public async Task Vence_12_horas_depois_da_entrada_mesmo_em_uso_e_a_reautenticacao_nao_estende()
    {
        using var http = _equipe.NovoAparelho();
        await http.EntrarAsync(_equipe, "marina");

        for (var passado = TimeSpan.Zero; passado < SessoesDoPainel.DuracaoMaxima - TimeSpan.FromMinutes(10); passado += TimeSpan.FromMinutes(10))
        {
            Avancar(TimeSpan.FromMinutes(10));
            Assert.Equal(HttpStatusCode.OK, (await http.GetAsync(Agenda)).StatusCode);
        }
        Assert.Equal(HttpStatusCode.NoContent, (await http.ReautenticarAsync(_equipe.Senhas["marina"])).StatusCode);

        Avancar(TimeSpan.FromMinutes(10)); // 12 h desde a entrada
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync(Agenda)).StatusCode);
    }

    [Fact]
    public async Task Sair_encerra_so_a_sessao_atual()
    {
        using var celular = _equipe.NovoAparelho();
        using var notebook = _equipe.NovoAparelho();
        await celular.EntrarAsync(_equipe, "marina");
        await notebook.EntrarAsync(_equipe, "marina");

        Assert.Equal(HttpStatusCode.NoContent, (await celular.PostarAsync("/api/painel/sair")).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await celular.GetAsync(Agenda)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await notebook.GetAsync(Agenda)).StatusCode);
        Assert.Equal(1, Ativas("marina"));
    }

    [Fact]
    public async Task Sair_de_todos_encerra_as_sessoes_do_usuario_e_exige_autenticacao_recente()
    {
        using var celular = _equipe.NovoAparelho();
        using var notebook = _equipe.NovoAparelho();
        using var doRafael = _equipe.NovoAparelho();
        await celular.EntrarAsync(_equipe, "marina");
        await notebook.EntrarAsync(_equipe, "marina");
        await doRafael.EntrarAsync(_equipe, "rafael");

        Avancar(TimeSpan.FromMinutes(11));
        await (await celular.PostarAsync("/api/painel/sair-de-todos")).AssertReautenticacaoAsync();
        Assert.Equal(2, Ativas("marina")); // nada foi encerrado

        Assert.Equal(HttpStatusCode.NoContent, (await celular.ReautenticarAsync(_equipe.Senhas["marina"])).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await celular.PostarAsync("/api/painel/sair-de-todos")).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await celular.GetAsync(Agenda)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await notebook.GetAsync(Agenda)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await doRafael.GetAsync(Agenda)).StatusCode);
    }

    [Fact]
    public async Task Reautenticar_nao_cria_sessao_nova()
    {
        using var http = _equipe.NovoAparelho();
        await http.EntrarAsync(_equipe, "marina");
        Avancar(TimeSpan.FromMinutes(11));

        var resposta = await http.ReautenticarAsync(_equipe.Senhas["marina"]);

        Assert.Equal(HttpStatusCode.NoContent, resposta.StatusCode);
        Assert.Equal(0, resposta.Content.Headers.ContentLength ?? 0);
        Assert.Equal(1, Ativas("marina"));
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync(Agenda)).StatusCode);
    }

    [Fact]
    public async Task Reautenticar_com_senha_errada_nao_derruba_a_sessao()
    {
        using var http = _equipe.NovoAparelho();
        await http.EntrarAsync(_equipe, "marina");

        var resposta = await http.ReautenticarAsync("senha-errada-" + Guid.NewGuid().ToString("N"));

        Assert.Equal(HttpStatusCode.BadRequest, resposta.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync(Agenda)).StatusCode);
    }

    [Fact]
    public async Task Rotas_do_painel_nao_ficam_em_cache()
    {
        using var http = _equipe.NovoAparelho();
        var login = await http.LoginAsync("marina", _equipe.Senhas["marina"]);
        Assert.Contains("no-store", login.Headers.CacheControl!.ToString());
        http.UsarToken((await login.Content.ReadFromJsonAsync<LoginResponse>(Equipe.Json))!.Token);
        Assert.Contains("no-store", (await http.GetAsync(Agenda)).Headers.CacheControl!.ToString());
    }
}
