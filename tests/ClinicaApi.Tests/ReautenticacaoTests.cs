using System.Net;
using System.Net.Http.Json;
using ClinicaApi.Contratos;
using ClinicaApi.Painel;

namespace ClinicaApi.Tests;

/// <summary>Ações sensíveis pedem senha ou passkey confirmadas nos últimos 10 minutos.</summary>
public sealed class ReautenticacaoTests : IDisposable
{
    private readonly Equipe _equipe = new();

    public void Dispose() => _equipe.Dispose();

    private async Task<(string Protocolo, int Bloqueio)> PrepararAsync(HttpClient http)
    {
        var agendado = await http.PostAsJsonAsync("/api/agendamentos", new NovoAgendamentoRequest
        {
            ServicoId = "individual", ProfissionalId = "marina", Inicio = new(2026, 12, 14, 8, 0, 0), Nome = "Paciente Teste",
            Email = "paciente@teste.com", Telefone = "(43) 99999-9999", ConsentimentoLgpd = true,
        }, Equipe.Json);
        var protocolo = (await agendado.Content.ReadFromJsonAsync<AgendamentoCriadoResponse>(Equipe.Json))!.Agendamento.Protocolo;
        var bloqueio = await http.PostAsJsonAsync("/api/painel/bloqueios", new { de = "2026-12-16", ate = "2026-12-16" });
        var id = (await bloqueio.Content.ReadFromJsonAsync<BloqueioCriadoResponse>(Equipe.Json))!.Bloqueio.Id;
        return (protocolo, id);
    }

    public static TheoryData<string> Rotas => new()
    {
        "cancelar sessão", "remover bloqueio", "opções de passkey", "cadastrar passkey", "remover passkey", "sair de todos",
    };

    private static Task<HttpResponseMessage> ChamarAsync(HttpClient http, string rota, string protocolo, int bloqueio) => rota switch
    {
        "cancelar sessão" => http.PostarAsync($"/api/painel/agendamentos/{protocolo}/cancelar"),
        "remover bloqueio" => http.DeleteAsync($"/api/painel/bloqueios/{bloqueio}"),
        "opções de passkey" => http.PostarAsync("/api/painel/passkeys/opcoes"),
        "cadastrar passkey" => http.PostarAsync("/api/painel/passkeys", new PasskeyCadastrarRequest { Id = "x", Nome = "celular", Resposta = "{}" }),
        "remover passkey" => http.DeleteAsync("/api/painel/passkeys/1"),
        "sair de todos" => http.PostarAsync("/api/painel/sair-de-todos"),
        _ => throw new ArgumentOutOfRangeException(nameof(rota)),
    };

    [Theory]
    [MemberData(nameof(Rotas))]
    public async Task Acao_sensivel_exige_autenticacao_recente(string rota)
    {
        using var http = _equipe.NovoAparelho();
        await http.EntrarAsync(_equipe, "marina");
        var (protocolo, bloqueio) = await PrepararAsync(http);

        _equipe.Api.Relogio.Advance(SessoesDoPainel.JanelaDeReautenticacao + TimeSpan.FromMinutes(1));
        await (await ChamarAsync(http, rota, protocolo, bloqueio)).AssertReautenticacaoAsync();
        // a sessão continua valendo: só a ação ficou esperando a confirmação
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/api/painel/agendamentos")).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await http.ReautenticarAsync(_equipe.Senhas["marina"])).StatusCode);
        var depois = await ChamarAsync(http, rota, protocolo, bloqueio);
        Assert.NotEqual(HttpStatusCode.Unauthorized, depois.StatusCode);
    }

    [Theory]
    [MemberData(nameof(Rotas))]
    public async Task Logo_depois_de_entrar_nao_pede_confirmacao(string rota)
    {
        using var http = _equipe.NovoAparelho();
        await http.EntrarAsync(_equipe, "marina");
        var (protocolo, bloqueio) = await PrepararAsync(http);
        _equipe.Api.Relogio.Advance(SessoesDoPainel.JanelaDeReautenticacao - TimeSpan.FromMinutes(1));

        Assert.NotEqual(HttpStatusCode.Unauthorized, (await ChamarAsync(http, rota, protocolo, bloqueio)).StatusCode);
    }

    [Fact]
    public async Task Leitura_e_bloqueio_novo_nao_pedem_confirmacao()
    {
        using var http = _equipe.NovoAparelho();
        await http.EntrarAsync(_equipe, "marina");
        _equipe.Api.Relogio.Advance(TimeSpan.FromMinutes(14));

        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/api/painel/agendamentos")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/api/painel/passkeys")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await http.PostAsJsonAsync("/api/painel/bloqueios", new { de = "2026-12-16", ate = "2026-12-16" })).StatusCode);
    }

    [Fact]
    public async Task Sem_sessao_a_reautenticacao_responde_401_comum()
    {
        using var http = _equipe.NovoAparelho();
        var resposta = await http.ReautenticarAsync(_equipe.Senhas["marina"]);
        Assert.Equal(HttpStatusCode.Unauthorized, resposta.StatusCode);
        Assert.NotEqual(TiposDeProblema.Reautenticacao, (await resposta.ProblemaAsync()).Type);
    }
}
