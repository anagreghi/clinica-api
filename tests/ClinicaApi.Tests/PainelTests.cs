using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ClinicaApi.Contratos;
using ClinicaApi.Dominio;
using ClinicaApi.Painel;
using Microsoft.AspNetCore.Hosting;

namespace ClinicaApi.Tests;

public sealed class PainelTests : IDisposable
{
    private const string Senha = "senha-so-de-teste";
    private const string Rota = "/api/painel/agendamentos";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly ApiFactory _api = new();
    private readonly HttpClient _http;

    public PainelTests() => _http = _api.WithWebHostBuilder(b => b
        .UseSetting("Painel:Senha", Senha)
        .UseSetting("Painel:Senhas:marina", "senha-da-marina")
        .UseSetting("Painel:Senhas:rafael", "senha-do-rafael")).CreateClient();

    public void Dispose() => _api.Dispose();

    private async Task<LoginResponse> EntrarAsync(string usuario = "adm", string senha = Senha)
    {
        var resposta = await _http.PostAsJsonAsync("/api/painel/login", new { usuario, senha });
        var login = await resposta.Content.ReadFromJsonAsync<LoginResponse>(Json);
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login!.Token);
        return login;
    }

    private async Task<AgendamentoResponse> AgendarAsync(string profissional, DateTime inicio)
    {
        var resposta = await _http.PostAsJsonAsync("/api/agendamentos", new NovoAgendamentoRequest
        {
            ServicoId = "individual", ProfissionalId = profissional, Inicio = inicio, Nome = "Paciente Teste",
            Email = "paciente@teste.com", Telefone = "(43) 99999-9999", ConsentimentoLgpd = true,
        }, Json);
        return (await resposta.Content.ReadFromJsonAsync<AgendamentoCriadoResponse>(Json))!.Agendamento;
    }

    private Task<List<AgendamentoPainelResponse>?> ListarAsync(string filtro = "") =>
        _http.GetFromJsonAsync<List<AgendamentoPainelResponse>>(Rota + filtro, Json);

    [Fact]
    public async Task Sem_token_ou_com_token_invalido_nao_ve_a_agenda()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _http.GetAsync(Rota)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _http.PostAsync($"{Rota}/ACL-1/cancelar", null)).StatusCode);

        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "inventado");
        Assert.Equal(HttpStatusCode.Unauthorized, (await _http.GetAsync(Rota)).StatusCode);
    }

    [Fact]
    public async Task Senha_errada_e_recusada() =>
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await _http.PostAsJsonAsync("/api/painel/login", new { usuario = "adm", senha = "errada" })).StatusCode);

    [Fact]
    public async Task Sem_senha_configurada_ninguem_entra()
    {
        using var http = _api.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.PostAsJsonAsync("/api/painel/login", new { usuario = "adm", senha = "qualquer" })).StatusCode);
    }

    [Fact]
    public async Task Token_expira()
    {
        await EntrarAsync();
        Assert.Equal(HttpStatusCode.OK, (await _http.GetAsync(Rota)).StatusCode);
        _api.Relogio.Advance(SessoesDoPainel.TempoOcioso + TimeSpan.FromMinutes(1));
        Assert.Equal(HttpStatusCode.Unauthorized, (await _http.GetAsync(Rota)).StatusCode);
    }

    [Fact]
    public async Task Lista_em_ordem_com_dados_do_paciente_e_filtros()
    {
        await AgendarAsync("rafael", new(2026, 12, 15, 13, 0, 0));
        await AgendarAsync("marina", new(2026, 12, 14, 8, 0, 0));
        await EntrarAsync();

        var todos = await ListarAsync();
        Assert.Equal(["marina", "rafael"], todos!.Select(a => a.ProfissionalId));
        Assert.Equal("(43) 99999-9999", todos![0].Telefone);

        Assert.Equal("rafael", Assert.Single((await ListarAsync("?profissionalId=rafael"))!).ProfissionalId);
        Assert.Equal("marina", Assert.Single((await ListarAsync("?ate=2026-12-14"))!).ProfissionalId);
        Assert.Equal("rafael", Assert.Single((await ListarAsync("?de=2026-12-15"))!).ProfissionalId);
    }

    [Fact]
    public async Task Profissional_ve_so_as_proprias_sessoes()
    {
        await AgendarAsync("rafael", new(2026, 12, 15, 13, 0, 0));
        await AgendarAsync("marina", new(2026, 12, 14, 8, 0, 0));

        Assert.Equal("marina", (await EntrarAsync("Marina", "senha-da-marina")).ProfissionalId);
        Assert.Equal("marina", Assert.Single((await ListarAsync())!).ProfissionalId);
        Assert.Empty((await ListarAsync("?profissionalId=rafael"))!);

        Assert.Null((await EntrarAsync("adm")).ProfissionalId);
        Assert.Equal(2, (await ListarAsync())!.Count);
    }

    [Fact]
    public async Task Profissional_nao_cancela_sessao_de_outro()
    {
        var doRafael = await AgendarAsync("rafael", new(2026, 12, 15, 13, 0, 0));

        await EntrarAsync("marina", "senha-da-marina");
        Assert.Equal(HttpStatusCode.NotFound, (await _http.PostAsync($"{Rota}/{doRafael.Protocolo}/cancelar", null)).StatusCode);

        await EntrarAsync("rafael", "senha-do-rafael");
        Assert.Equal(StatusAgendamento.Confirmado, Assert.Single((await ListarAsync())!).Status);
        Assert.Equal(HttpStatusCode.OK, (await _http.PostAsync($"{Rota}/{doRafael.Protocolo}/cancelar", null)).StatusCode);
    }

    [Theory]
    [InlineData("adm", "senha-da-marina")]
    [InlineData("rafael", "senha-da-marina")]
    [InlineData("marina", Senha)]
    [InlineData("beatriz", Senha)] // sem senha configurada
    [InlineData("ninguem", Senha)]
    public async Task Senha_vale_so_para_o_proprio_usuario(string usuario, string senha) =>
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await _http.PostAsJsonAsync("/api/painel/login", new { usuario, senha })).StatusCode);

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public async Task So_a_senha_nao_basta(string? usuario) =>
        Assert.Equal(HttpStatusCode.BadRequest,
            (await _http.PostAsJsonAsync("/api/painel/login", new { usuario, senha = Senha })).StatusCode);

    [Fact]
    public async Task Trocar_o_usuario_no_token_invalida_o_acesso()
    {
        // o token é aleatório e não carrega o usuário: qualquer mudança nele, ou um usuário colado na frente, não vale
        var token = (await EntrarAsync("marina", "senha-da-marina")).Token;
        var trocado = (token[0] == 'A' ? "B" : "A") + token[1..];
        foreach (var falso in new[] { "adm." + token, "rafael." + token, trocado, token[..^1] })
        {
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", falso);
            Assert.Equal(HttpStatusCode.Unauthorized, (await _http.GetAsync(Rota)).StatusCode);
        }
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        Assert.Equal(HttpStatusCode.OK, (await _http.GetAsync(Rota)).StatusCode);
    }

    [Fact]
    public async Task Clinica_cancela_fora_do_prazo_e_libera_o_horario()
    {
        var sessao = await AgendarAsync("marina", new(2026, 12, 14, 8, 0, 0));
        _api.Relogio.Advance(TimeSpan.FromDays(3)); // domingo 9h: faltam menos de 24 h
        await EntrarAsync();

        var resposta = await _http.PostAsync($"{Rota}/{sessao.Protocolo}/cancelar", null);
        var cancelado = await resposta.Content.ReadFromJsonAsync<AgendamentoPainelResponse>(Json);

        Assert.Equal(StatusAgendamento.Cancelado, cancelado!.Status);
        var livres = await _http.GetFromJsonAsync<DisponibilidadeResponse>(
            "/api/disponibilidade?servicoId=individual&profissionalId=marina&data=2026-12-14", Json);
        Assert.Contains("08:00", livres!.Dias[0].Profissionais[0].Horarios);
        Assert.Equal(HttpStatusCode.NotFound, (await _http.PostAsync($"{Rota}/ACL-NADA/cancelar", null)).StatusCode);
    }
}
