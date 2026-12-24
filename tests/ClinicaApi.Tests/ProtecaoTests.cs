using System.Net;
using System.Net.Http.Json;
using ClinicaApi.Agenda;
using ClinicaApi.Protecao;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Time.Testing;

namespace ClinicaApi.Tests;

public sealed class ProtecaoTests : IDisposable
{
    private const string Ip = "X-Ip-Teste";
    // 15 caracteres ou mais, gerada a cada execução; o verificador de vazamentos dos testes não a conhece
    private static readonly string Senha = Equipe.Gerar("adm");
    private readonly ApiFactory _api = new();
    private readonly HttpClient _http;

    public ProtecaoTests() => _http = _api.WithWebHostBuilder(b => b
        .UseSetting("Proxy:HeaderIp", Ip)
        .UseSetting("Agenda:AgendamentosPorDia", "2")
        .UseSetting("Painel:Senha", Senha)).CreateClient();

    public void Dispose() => _api.Dispose();

    private Task<HttpResponseMessage> EnviarAsync(string rota, object corpo, string ip)
    {
        var pedido = new HttpRequestMessage(HttpMethod.Post, rota) { Content = JsonContent.Create(corpo) };
        pedido.Headers.Add(Ip, ip);
        return _http.SendAsync(pedido);
    }

    private Task<HttpResponseMessage> AgendarAsync(string inicio, string ip = "203.0.113.1", object? modalidade = null,
        string servico = "individual", string profissional = "marina") => EnviarAsync("/api/agendamentos", new
    {
        servicoId = servico, profissionalId = profissional, inicio, modalidade = modalidade ?? "Presencial",
        nome = "Paciente Teste", email = "p@teste.com", telefone = "(43) 99999-9999", consentimentoLgpd = true,
    }, ip);

    private async Task<HttpStatusCode> EntrarAsync(string senha, string ip) =>
        (await EnviarAsync("/api/painel/login", new { usuario = "adm", senha }, ip)).StatusCode;

    [Fact]
    public async Task Limita_as_reservas_do_mesmo_visitante_por_dia()
    {
        Assert.Equal(HttpStatusCode.Created, (await AgendarAsync("2026-12-14T08:00:00")).StatusCode);
        // horário ocupado não gasta o limite
        Assert.Equal(HttpStatusCode.Conflict, (await AgendarAsync("2026-12-14T08:00:00")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await AgendarAsync("2026-12-14T09:00:00")).StatusCode);

        Assert.Equal(HttpStatusCode.TooManyRequests, (await AgendarAsync("2026-12-14T10:00:00")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await AgendarAsync("2026-12-14T10:00:00", "203.0.113.2")).StatusCode);

        _api.Relogio.Advance(TimeSpan.FromDays(1));
        Assert.Equal(HttpStatusCode.Created, (await AgendarAsync("2026-12-14T11:00:00")).StatusCode);
    }

    [Fact]
    public async Task Senhas_erradas_de_varios_enderecos_bloqueiam_o_usuario()
    {
        Assert.Equal(HttpStatusCode.OK, await EntrarAsync(Senha, "198.51.100.1"));

        for (var i = 1; i < ProtecaoLogin.MaximoDeErros; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, await EntrarAsync("errada", $"203.0.113.{i}"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await EntrarAsync("errada", "203.0.113.10"));

        // bloqueado: nem a senha certa é avaliada, de endereço novo ou da rede em que a equipe já entrou
        // (quem tem passkey continua entrando com ela)
        Assert.Equal(HttpStatusCode.TooManyRequests, await EntrarAsync(Senha, "203.0.113.99"));
        Assert.Equal(HttpStatusCode.TooManyRequests, await EntrarAsync(Senha, "198.51.100.1"));

        _api.Relogio.Advance(ProtecaoLogin.TempoDeBloqueio);
        Assert.Equal(HttpStatusCode.OK, await EntrarAsync(Senha, "203.0.113.99"));
    }

    [Theory]
    [InlineData("9999-12-31")]
    [InlineData("0001-01-01")]
    public async Task Data_fora_da_agenda_nao_gera_erro_interno(string data)
    {
        var livres = await _http.GetAsync($"/api/disponibilidade?servicoId=individual&data={data}");
        Assert.Equal(HttpStatusCode.OK, livres.StatusCode);
        Assert.Contains("\"dias\":[]", await livres.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.Conflict, (await AgendarAsync($"{data}T23:30:00")).StatusCode);
    }

    [Fact]
    public async Task Painel_aceita_a_ultima_data_do_calendario_e_recusa_bloqueio_nela()
    {
        var login = await (await EnviarAsync("/api/painel/login", new { usuario = "adm", senha = Senha }, "198.51.100.1"))
            .Content.ReadFromJsonAsync<Contratos.LoginResponse>();
        _http.DefaultRequestHeaders.Authorization = new("Bearer", login!.Token);

        Assert.Equal(HttpStatusCode.OK, (await _http.GetAsync("/api/painel/agendamentos?ate=9999-12-31")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _http.PostAsJsonAsync("/api/painel/bloqueios",
            new { profissionalId = "marina", de = "9999-12-31", ate = "9999-12-31" })).StatusCode);
    }

    [Theory]
    [InlineData(99)]
    [InlineData(1)]
    public async Task Modalidade_em_numero_e_recusada(int modalidade) =>
        Assert.Equal(HttpStatusCode.BadRequest,
            (await AgendarAsync("2026-12-14T08:00:00", modalidade: modalidade, servico: "infantil", profissional: "beatriz")).StatusCode);

    [Fact]
    public async Task Respostas_com_dados_do_paciente_nao_ficam_em_cache()
    {
        var criado = await AgendarAsync("2026-12-14T08:00:00");
        Assert.True(criado.Headers.CacheControl?.NoStore);

        var corpo = await criado.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        var consulta = new HttpRequestMessage(HttpMethod.Get, criado.Headers.Location);
        consulta.Headers.Add(CodigoAcesso.Header, corpo.GetProperty("codigoAcesso").GetString());
        var resposta = await _http.SendAsync(consulta);
        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.True(resposta.Headers.CacheControl?.NoStore);
    }

    [Theory]
    [InlineData("203.0.113.7", "203.0.113.7")]
    [InlineData("::ffff:203.0.113.7", "203.0.113.7")]
    [InlineData("2001:db8:1:2:aaaa::1", "2001:db8:1:2::/64")]
    public void Enderecos_da_mesma_rede_IPv6_contam_juntos(string ip, string esperado) =>
        Assert.Equal(esperado, Visitante.Rede(IPAddress.Parse(ip)));

    [Fact]
    public async Task Janela_nao_passa_do_maximo_com_usos_simultaneos()
    {
        var janela = new JanelaDeUso(new FakeTimeProvider(), 3, TimeSpan.FromMinutes(1));
        var usos = await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => Task.Run(() => janela.Registrar("a"))));
        Assert.Equal(3, usos.Count(u => u is not null));
    }
}
