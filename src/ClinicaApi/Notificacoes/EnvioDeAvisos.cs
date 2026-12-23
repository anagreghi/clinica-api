using System.Globalization;
using Microsoft.Extensions.Options;

namespace ClinicaApi.Notificacoes;

/// <summary>
/// Envia os avisos em segundo plano pela API HTTP da Brevo (o plano gratuito do Render bloqueia as portas de SMTP).
/// Falha de envio vai para o log e nunca afeta o agendamento.
/// </summary>
public sealed class EnvioDeAvisos(
    FilaDeAvisos fila, IHttpClientFactory http, IOptions<NotificacaoOptions> opcoes, ILogger<EnvioDeAvisos> log)
    : BackgroundService
{
    public const string Cliente = "brevo";

    private readonly NotificacaoOptions _opcoes = opcoes.Value;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_opcoes.ApiKey) || string.IsNullOrWhiteSpace(_opcoes.Remetente))
            log.LogInformation("Aviso por e-mail desligado: configure Notificacao:ApiKey e Notificacao:Remetente.");

        await foreach (var aviso in fila.Leitor.ReadAllAsync(ct))
        {
            try
            {
                await EnviarAsync(aviso, ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                log.LogError(ex, "Falha ao avisar o profissional sobre {Protocolo}", aviso.Protocolo);
            }
        }
    }

    private async Task EnviarAsync(AvisoDeAgendamento aviso, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_opcoes.ApiKey) || string.IsNullOrWhiteSpace(_opcoes.Remetente))
            return;
        if (_opcoes.DestinoDe(aviso.ProfissionalId) is not { } destino)
        {
            log.LogWarning("Sem e-mail configurado para {Profissional}; {Protocolo} não foi avisado",
                aviso.ProfissionalId, aviso.Protocolo);
            return;
        }

        var quando = aviso.Inicio.ToString("dd/MM/yyyy 'às' HH:mm", CultureInfo.InvariantCulture);
        var texto = $"""
            Olá, {aviso.Profissional}.

            Uma nova sessão foi agendada com você:

            {aviso.Servico} ({aviso.Modalidade})
            {quando}
            Protocolo: {aviso.Protocolo}

            Os dados do paciente estão no painel da clínica.
            {_opcoes.UrlPainel}
            """;

        using var pedido = new HttpRequestMessage(HttpMethod.Post, "https://api.brevo.com/v3/smtp/email")
        {
            Content = JsonContent.Create(new
            {
                sender = new { name = "Acolher", email = _opcoes.Remetente },
                to = new[] { new { email = destino, name = aviso.Profissional } },
                subject = $"Nova sessão: {quando}",
                textContent = texto,
            }),
        };
        pedido.Headers.Add("api-key", _opcoes.ApiKey);

        using var resposta = await http.CreateClient(Cliente).SendAsync(pedido, ct);
        if (resposta.IsSuccessStatusCode)
            log.LogInformation("Aviso de {Protocolo} enviado", aviso.Protocolo);
        else
            log.LogError("Brevo recusou o aviso de {Protocolo}: {Status} {Corpo}",
                aviso.Protocolo, (int)resposta.StatusCode, await resposta.Content.ReadAsStringAsync(ct));
    }
}
