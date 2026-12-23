using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Channels;
using ClinicaApi.Notificacoes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace ClinicaApi.Tests;

public sealed class NotificacaoTests : IDisposable
{
    private readonly ApiFactory _api = new();
    private readonly BrevoFalsa _brevo = new();

    public void Dispose() => _api.Dispose();

    private HttpClient Subir(params (string Chave, string Valor)[] config) => _api.WithWebHostBuilder(b =>
    {
        foreach (var (chave, valor) in config)
            b.UseSetting($"Notificacao:{chave}", valor);
        b.ConfigureServices(s => s.AddHttpClient(EnvioDeAvisos.Cliente).ConfigurePrimaryHttpMessageHandler(() => _brevo));
    }).CreateClient();

    private static Task<HttpResponseMessage> AgendarAsync(HttpClient http, string profissional = "marina", int hora = 8) =>
        http.PostAsJsonAsync("/api/agendamentos", new
        {
            servicoId = "individual", profissionalId = profissional, inicio = new DateTime(2026, 12, 14, hora, 0, 0),
            modalidade = "Presencial", nome = "Paciente Sigiloso", email = "paciente@teste.com",
            telefone = "(43) 99999-9999", mensagem = "assunto particular", consentimentoLgpd = true,
        });

    [Fact]
    public async Task Avisa_o_profissional_sem_expor_dados_do_paciente()
    {
        using var http = Subir(("ApiKey", "chave"), ("Remetente", "clinica@teste.com"),
            ("Emails:marina", "marina@teste.com"), ("EmailPadrao", "geral@teste.com"));

        Assert.Equal(HttpStatusCode.Created, (await AgendarAsync(http)).StatusCode);

        var (chave, corpo) = await _brevo.ProximoAsync();
        var json = JsonDocument.Parse(corpo).RootElement;
        var texto = json.GetProperty("textContent").GetString()!;
        Assert.Equal("chave", chave);
        Assert.Equal("clinica@teste.com", json.GetProperty("sender").GetProperty("email").GetString());
        Assert.Equal("marina@teste.com", json.GetProperty("to")[0].GetProperty("email").GetString());
        Assert.Contains("14/12/2026 às 08:00", texto);
        Assert.Contains("ACL-261214-", texto);
        Assert.Contains("/painel", texto);
        foreach (var dado in new[] { "Sigiloso", "paciente@teste.com", "99999", "particular" })
            Assert.DoesNotContain(dado, corpo);
    }

    [Fact]
    public async Task Sem_email_proprio_usa_o_padrao()
    {
        using var http = Subir(("ApiKey", "chave"), ("Remetente", "clinica@teste.com"), ("EmailPadrao", "geral@teste.com"));

        await AgendarAsync(http);

        Assert.Contains("geral@teste.com", (await _brevo.ProximoAsync()).Corpo);
    }

    [Fact]
    public async Task Falha_no_envio_nao_impede_o_agendamento_nem_os_proximos_avisos()
    {
        using var http = Subir(("ApiKey", "chave"), ("Remetente", "clinica@teste.com"), ("EmailPadrao", "geral@teste.com"));
        _brevo.FalharProximo = true;

        Assert.Equal(HttpStatusCode.Created, (await AgendarAsync(http)).StatusCode);
        await _brevo.ProximoAsync();

        Assert.Equal(HttpStatusCode.Created, (await AgendarAsync(http, hora: 14)).StatusCode);
        Assert.Contains("14:00", (await _brevo.ProximoAsync()).Corpo);
    }

    [Fact]
    public async Task Horario_recusado_nao_gera_aviso()
    {
        using var http = Subir(("ApiKey", "chave"), ("Remetente", "clinica@teste.com"), ("EmailPadrao", "geral@teste.com"));

        await AgendarAsync(http);
        Assert.Equal(HttpStatusCode.Conflict, (await AgendarAsync(http)).StatusCode);
        await AgendarAsync(http, hora: 14);

        // a fila é em ordem: se a recusa tivesse gerado aviso, ele viria antes do das 14h
        Assert.Contains("08:00", (await _brevo.ProximoAsync()).Corpo);
        Assert.Contains("14:00", (await _brevo.ProximoAsync()).Corpo);
    }

    private sealed class BrevoFalsa : HttpMessageHandler
    {
        private readonly Channel<(string Chave, string Corpo)> _recebidos = Channel.CreateUnbounded<(string, string)>();

        public bool FalharProximo { get; set; }

        public async Task<(string Chave, string Corpo)> ProximoAsync() =>
            await _recebidos.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage pedido, CancellationToken ct)
        {
            var falhar = FalharProximo;
            FalharProximo = false;
            // reescreve sem os escapes \u00XX para as verificações de texto
            var corpo = JsonSerializer.Serialize(await pedido.Content!.ReadFromJsonAsync<JsonElement>(ct),
                new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
            _recebidos.Writer.TryWrite((pedido.Headers.GetValues("api-key").Single(), corpo));
            return falhar ? throw new HttpRequestException("sem rede") : new HttpResponseMessage(HttpStatusCode.Created);
        }
    }
}
