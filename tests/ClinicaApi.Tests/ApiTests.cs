using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ClinicaApi.Agenda;
using ClinicaApi.Contratos;
using ClinicaApi.Dominio;
using Microsoft.AspNetCore.Mvc;

namespace ClinicaApi.Tests;

public sealed class ApiTests : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    // segunda 14/12/2026: Marina atende 8–12 e 14–18
    private static readonly DateTime Segunda8h = new(2026, 12, 14, 8, 0, 0);

    private readonly ApiFactory _api = new();
    private readonly HttpClient _http;

    public ApiTests() => _http = _api.CreateClient();

    public void Dispose() => _api.Dispose();

    private static NovoAgendamentoRequest Pedido(string servico = "individual", string profissional = "marina",
        DateTime? inicio = null, Modalidade modalidade = Modalidade.Presencial) => new()
    {
        ServicoId = servico,
        ProfissionalId = profissional,
        Inicio = inicio ?? Segunda8h,
        Modalidade = modalidade,
        Nome = "Paciente Teste",
        Email = "paciente@teste.com",
        Telefone = "(43) 99999-9999",
        ConsentimentoLgpd = true,
    };

    private async Task<AgendamentoCriadoResponse> AgendarAsync(NovoAgendamentoRequest? pedido = null)
    {
        var resposta = await _http.PostAsJsonAsync("/api/agendamentos", pedido ?? Pedido(), Json);
        Assert.Equal(HttpStatusCode.Created, resposta.StatusCode);
        return (await resposta.Content.ReadFromJsonAsync<AgendamentoCriadoResponse>(Json))!;
    }

    private async Task<HttpResponseMessage> EnviarAsync(HttpMethod metodo, string url, string? codigo)
    {
        var req = new HttpRequestMessage(metodo, url);
        if (codigo is not null)
            req.Headers.Add(CodigoAcesso.Header, codigo);
        return await _http.SendAsync(req);
    }

    private async Task<List<string>> HorariosAsync(string servico, string profissional, DateOnly data)
    {
        var disp = await _http.GetFromJsonAsync<DisponibilidadeResponse>(
            $"/api/disponibilidade?servicoId={servico}&profissionalId={profissional}&data={data:yyyy-MM-dd}", Json);
        return disp!.Dias.SelectMany(d => d.Profissionais).SelectMany(p => p.Horarios).ToList();
    }

    [Fact]
    public async Task Lista_servicos_e_profissionais_da_semente()
    {
        var servicos = await _http.GetFromJsonAsync<List<ServicoResponse>>("/api/servicos", Json);
        var profissionais = await _http.GetFromJsonAsync<List<ProfissionalResponse>>("/api/profissionais", Json);

        Assert.Equal(["individual", "casal", "infantil", "avaliacao"], servicos!.Select(s => s.Id));
        Assert.Equal(3, profissionais!.Count);
        Assert.Contains("casal", profissionais.Single(p => p.Id == "marina").Servicos);
    }

    [Fact]
    public async Task Disponibilidade_respeita_duracao_intervalo_e_expediente()
    {
        var horarios = await HorariosAsync("casal", "marina", DateOnly.FromDateTime(Segunda8h));
        // 80 min + 10 de intervalo, nas janelas 8–12 e 14–18
        Assert.Equal(["08:00", "09:30", "14:00", "15:30"], horarios);
    }

    [Fact]
    public async Task Disponibilidade_sem_data_pula_feriado_e_dias_sem_expediente()
    {
        var disp = await _http.GetFromJsonAsync<DisponibilidadeResponse>(
            "/api/disponibilidade?servicoId=casal", Json);

        Assert.NotEmpty(disp!.Dias);
        Assert.DoesNotContain(disp.Dias, d => d.Data == new DateOnly(2026, 12, 25));
        Assert.All(disp.Dias, d => Assert.Contains(d.DiaSemana,
            new[] { DayOfWeek.Monday, DayOfWeek.Wednesday, DayOfWeek.Friday }));
    }

    [Fact]
    public async Task Disponibilidade_de_servico_inexistente_retorna_404()
    {
        var resposta = await _http.GetAsync("/api/disponibilidade?servicoId=xyz");
        Assert.Equal(HttpStatusCode.NotFound, resposta.StatusCode);
    }

    [Fact]
    public async Task Agendar_retorna_201_protocolo_codigo_e_location()
    {
        var resposta = await _http.PostAsJsonAsync("/api/agendamentos", Pedido(), Json);
        var corpo = await resposta.Content.ReadFromJsonAsync<AgendamentoCriadoResponse>(Json);

        Assert.Equal(HttpStatusCode.Created, resposta.StatusCode);
        Assert.Matches(@"^ACL-261214-[A-Z2-9]{4}$", corpo!.Agendamento.Protocolo);
        Assert.Equal(8, corpo.CodigoAcesso.Length);
        Assert.Equal(Segunda8h.AddMinutes(50), corpo.Agendamento.Fim);
        Assert.EndsWith($"/api/agendamentos/{corpo.Agendamento.Protocolo}", resposta.Headers.Location!.ToString());
    }

    [Fact]
    public async Task Horario_agendado_sai_da_disponibilidade()
    {
        await AgendarAsync();
        var horarios = await HorariosAsync("individual", "marina", DateOnly.FromDateTime(Segunda8h));
        Assert.DoesNotContain("08:00", horarios);
        Assert.Contains("09:00", horarios);
    }

    [Fact]
    public async Task Sessao_longa_bloqueia_horarios_que_se_sobrepoem()
    {
        // casal 9:30–10:50 + 10 min de intervalo → individual das 9h e 10h conflitam, 11h fica livre
        await AgendarAsync(Pedido("casal", inicio: Segunda8h.AddMinutes(90)));
        var horarios = await HorariosAsync("individual", "marina", DateOnly.FromDateTime(Segunda8h));
        Assert.Equal(["08:00", "11:00", "14:00", "15:00", "16:00", "17:00"], horarios);
    }

    [Fact]
    public async Task Nao_permite_reservar_o_mesmo_horario_duas_vezes()
    {
        await AgendarAsync();
        var resposta = await _http.PostAsJsonAsync("/api/agendamentos", Pedido(), Json);
        Assert.Equal(HttpStatusCode.Conflict, resposta.StatusCode);
    }

    [Fact]
    public async Task Reservas_simultaneas_do_mesmo_horario_so_uma_vence()
    {
        var respostas = await Task.WhenAll(Enumerable.Range(0, 5)
            .Select(_ => _http.PostAsJsonAsync("/api/agendamentos", Pedido(), Json)));

        Assert.Single(respostas, r => r.StatusCode == HttpStatusCode.Created);
        Assert.Equal(4, respostas.Count(r => r.StatusCode == HttpStatusCode.Conflict));
    }

    [Theory]
    [InlineData("2026-12-14T08:30:00")] // fora da grade
    [InlineData("2026-12-15T08:00:00")] // terça: Marina não atende
    [InlineData("2026-12-25T08:00:00")] // Natal
    [InlineData("2026-12-10T14:00:00")] // hoje, menos de 12 h de antecedência
    [InlineData("2027-02-01T08:00:00")] // além de 21 dias
    public async Task Recusa_horarios_fora_das_regras(string inicio)
    {
        var resposta = await _http.PostAsJsonAsync("/api/agendamentos", Pedido(inicio: DateTime.Parse(inicio)), Json);
        Assert.Equal(HttpStatusCode.Conflict, resposta.StatusCode);
    }

    [Fact]
    public async Task Valida_campos_e_devolve_erros_por_campo()
    {
        var pedido = Pedido();
        pedido.Email = "sem-arroba";
        pedido.Telefone = "123";
        pedido.ConsentimentoLgpd = false;

        var resposta = await _http.PostAsJsonAsync("/api/agendamentos", pedido, Json);
        var problema = await resposta.Content.ReadFromJsonAsync<ValidationProblemDetails>(Json);

        Assert.Equal(HttpStatusCode.BadRequest, resposta.StatusCode);
        Assert.Contains("Email", problema!.Errors.Keys);
        Assert.Contains("Telefone", problema.Errors.Keys);
        Assert.Contains("ConsentimentoLgpd", problema.Errors.Keys);
    }

    [Fact]
    public async Task Recusa_profissional_que_nao_atende_o_servico()
    {
        var resposta = await _http.PostAsJsonAsync("/api/agendamentos", Pedido("infantil", "marina"), Json);
        var problema = await resposta.Content.ReadFromJsonAsync<ValidationProblemDetails>(Json);

        Assert.Equal(HttpStatusCode.BadRequest, resposta.StatusCode);
        Assert.Contains("profissionalId", problema!.Errors.Keys);
    }

    [Fact]
    public async Task Recusa_online_para_servico_somente_presencial()
    {
        var pedido = Pedido("infantil", "beatriz", Segunda8h, Modalidade.Online);
        var resposta = await _http.PostAsJsonAsync("/api/agendamentos", pedido, Json);
        Assert.Equal(HttpStatusCode.BadRequest, resposta.StatusCode);
    }

    [Fact]
    public async Task Consulta_exige_o_codigo_de_acesso_correto()
    {
        var criado = await AgendarAsync();
        var url = $"/api/agendamentos/{criado.Agendamento.Protocolo}";

        Assert.Equal(HttpStatusCode.NotFound, (await EnviarAsync(HttpMethod.Get, url, null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await EnviarAsync(HttpMethod.Get, url, "ERRADO22")).StatusCode);

        var ok = await EnviarAsync(HttpMethod.Get, url, criado.CodigoAcesso.ToLowerInvariant());
        var agendamento = await ok.Content.ReadFromJsonAsync<AgendamentoResponse>(Json);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(StatusAgendamento.Confirmado, agendamento!.Status);
        Assert.Equal("Marina Costa", agendamento.Profissional);
    }

    [Fact]
    public async Task Cancelar_libera_o_horario()
    {
        var criado = await AgendarAsync();
        var resposta = await EnviarAsync(HttpMethod.Post,
            $"/api/agendamentos/{criado.Agendamento.Protocolo}/cancelar", criado.CodigoAcesso);
        var cancelado = await resposta.Content.ReadFromJsonAsync<AgendamentoResponse>(Json);

        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        Assert.Equal(StatusAgendamento.Cancelado, cancelado!.Status);
        Assert.Contains("08:00", await HorariosAsync("individual", "marina", DateOnly.FromDateTime(Segunda8h)));

        // o mesmo horário pode ser reservado de novo
        await AgendarAsync();
    }

    [Fact]
    public async Task Nao_cancela_duas_vezes()
    {
        var criado = await AgendarAsync();
        var url = $"/api/agendamentos/{criado.Agendamento.Protocolo}/cancelar";
        await EnviarAsync(HttpMethod.Post, url, criado.CodigoAcesso);

        var segunda = await EnviarAsync(HttpMethod.Post, url, criado.CodigoAcesso);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, segunda.StatusCode);
    }

    [Fact]
    public async Task Nao_cancela_online_a_menos_de_24_horas()
    {
        var criado = await AgendarAsync();
        // avança para domingo 13/12 às 10h (Brasília): faltam 22 h para a sessão
        _api.Relogio.SetUtcNow(new DateTimeOffset(2026, 12, 13, 13, 0, 0, TimeSpan.Zero));

        var resposta = await EnviarAsync(HttpMethod.Post,
            $"/api/agendamentos/{criado.Agendamento.Protocolo}/cancelar", criado.CodigoAcesso);
        var problema = await resposta.Content.ReadFromJsonAsync<ProblemDetails>(Json);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, resposta.StatusCode);
        Assert.Contains("24 horas", problema!.Detail);
    }

    [Fact]
    public async Task Documentacao_e_health_check_respondem()
    {
        Assert.Equal(HttpStatusCode.OK, (await _http.GetAsync("/openapi/v1.json")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _http.GetAsync("/docs")).StatusCode);
        Assert.Equal("Healthy", await _http.GetStringAsync("/health"));
    }
}
