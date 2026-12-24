using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ClinicaApi.Contratos;
using Microsoft.AspNetCore.Hosting;

namespace ClinicaApi.Tests;

public sealed class BloqueioTests : IDisposable
{
    private const string Rota = "/api/painel/bloqueios";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    // gerado a cada execução: as senhas têm o tamanho mínimo exigido (15) sem ser senha de verdade
    private static readonly string Sufixo = Guid.NewGuid().ToString("N");

    private readonly ApiFactory _api = new();
    private readonly HttpClient _http;

    public BloqueioTests() => _http = _api.WithWebHostBuilder(b => b
        .UseSetting("Painel:Senha", Senha("adm"))
        .UseSetting("Painel:Senhas:marina", Senha("marina"))
        .UseSetting("Painel:Senhas:rafael", Senha("rafael"))).CreateClient();

    private static string Senha(string usuario) => $"s-{usuario}-{Sufixo}";

    public void Dispose() => _api.Dispose();

    private async Task EntrarAsync(string usuario)
    {
        var resposta = await _http.PostAsJsonAsync("/api/painel/login", new { usuario, senha = Senha(usuario) });
        var login = await resposta.Content.ReadFromJsonAsync<LoginResponse>(Json);
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login!.Token);
    }

    private Task<HttpResponseMessage> BloquearAsync(string de, string ate, string? horaInicio = null, string? horaFim = null,
        string? profissionalId = null) =>
        _http.PostAsJsonAsync(Rota, new { profissionalId, de, ate, horaInicio, horaFim });

    private static async Task<BloqueioCriadoResponse> LerAsync(HttpResponseMessage resposta)
    {
        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        return (await resposta.Content.ReadFromJsonAsync<BloqueioCriadoResponse>(Json))!;
    }

    private async Task<List<string>> HorariosAsync(string profissional, string data)
    {
        var disp = await _http.GetFromJsonAsync<DisponibilidadeResponse>(
            $"/api/disponibilidade?servicoId=individual&profissionalId={profissional}&data={data}", Json);
        return disp!.Dias.SelectMany(d => d.Profissionais).SelectMany(p => p.Horarios).ToList();
    }

    private Task<HttpResponseMessage> AgendarAsync(string inicio) => _http.PostAsJsonAsync("/api/agendamentos", new
    {
        servicoId = "individual", profissionalId = "marina", inicio, modalidade = "Presencial",
        nome = "Paciente Teste", email = "p@teste.com", telefone = "(43) 99999-9999", consentimentoLgpd = true,
    });

    [Fact]
    public async Task Dia_bloqueado_some_da_disponibilidade_e_recusa_reserva_ate_ser_liberado()
    {
        var antes = await HorariosAsync("marina", "2026-12-14");
        Assert.NotEmpty(antes);
        await EntrarAsync("marina");

        var criado = await LerAsync(await BloquearAsync("2026-12-14", "2026-12-15"));

        Assert.Equal("marina", criado.Bloqueio.ProfissionalId);
        Assert.Empty(await HorariosAsync("marina", "2026-12-14"));
        Assert.Equal(HttpStatusCode.Conflict, (await AgendarAsync("2026-12-14T08:00:00")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await _http.DeleteAsync($"{Rota}/{criado.Bloqueio.Id}")).StatusCode);
        Assert.Equal(antes, await HorariosAsync("marina", "2026-12-14"));
    }

    [Fact]
    public async Task Faixa_de_horas_tira_so_os_horarios_atingidos()
    {
        await EntrarAsync("marina");
        // sessões de 50 min às 8h, 9h, 10h, 11h...: 9h30 atinge a das 9h; a das 11h só encosta no fim
        await LerAsync(await BloquearAsync("2026-12-14", "2026-12-14", "09:30:00", "11:00:00"));

        var horarios = await HorariosAsync("marina", "2026-12-14");
        Assert.Contains("08:00", horarios);
        Assert.DoesNotContain("09:00", horarios);
        Assert.DoesNotContain("10:00", horarios);
        Assert.Contains("11:00", horarios);
        Assert.Contains("14:00", horarios);
    }

    [Fact]
    public async Task Sessao_ja_marcada_continua_e_e_informada()
    {
        Assert.Equal(HttpStatusCode.Created, (await AgendarAsync("2026-12-14T08:00:00")).StatusCode);
        await EntrarAsync("marina");

        Assert.Equal(0, (await LerAsync(await BloquearAsync("2026-12-14", "2026-12-14", "14:00:00", "18:00:00"))).SessoesMarcadas);
        Assert.Equal(1, (await LerAsync(await BloquearAsync("2026-12-14", "2026-12-14"))).SessoesMarcadas);
        var sessoes = await _http.GetFromJsonAsync<List<AgendamentoPainelResponse>>("/api/painel/agendamentos", Json);
        Assert.Equal(Dominio.StatusAgendamento.Confirmado, Assert.Single(sessoes!).Status);
    }

    [Fact]
    public async Task Cada_profissional_mexe_so_nos_proprios_bloqueios()
    {
        await EntrarAsync("rafael");
        var doRafael = (await LerAsync(await BloquearAsync("2026-12-15", "2026-12-15"))).Bloqueio;

        await EntrarAsync("marina");
        Assert.Empty((await _http.GetFromJsonAsync<List<BloqueioResponse>>(Rota, Json))!);
        Assert.Equal(HttpStatusCode.NotFound, (await _http.DeleteAsync($"{Rota}/{doRafael.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await BloquearAsync("2026-12-15", "2026-12-15", profissionalId: "rafael")).StatusCode);

        await EntrarAsync("adm");
        Assert.Equal(HttpStatusCode.BadRequest, (await BloquearAsync("2026-12-14", "2026-12-14")).StatusCode);
        await LerAsync(await BloquearAsync("2026-12-14", "2026-12-14", profissionalId: "marina"));
        Assert.Equal(["marina", "rafael"],
            (await _http.GetFromJsonAsync<List<BloqueioResponse>>(Rota, Json))!.Select(b => b.ProfissionalId));
    }

    [Fact]
    public async Task Sem_login_nao_ve_nem_cria_bloqueio()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _http.GetAsync(Rota)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await BloquearAsync("2026-12-14", "2026-12-14")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await _http.DeleteAsync($"{Rota}/1")).StatusCode);
    }

    [Fact]
    public async Task Periodo_invalido_e_recusado()
    {
        await EntrarAsync("marina");
        Assert.Equal(HttpStatusCode.BadRequest, (await BloquearAsync("2026-12-15", "2026-12-14")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await BloquearAsync("2026-12-01", "2026-12-02")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await BloquearAsync("2026-12-14", "2026-12-14", "09:00:00")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await BloquearAsync("2026-12-14", "2026-12-14", "10:00:00", "09:00:00")).StatusCode);
    }
}
