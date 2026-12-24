using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using ClinicaApi.Agenda;
using ClinicaApi.Dados;
using ClinicaApi.Endpoints;
using ClinicaApi.Notificacoes;
using ClinicaApi.Painel;
using ClinicaApi.Protecao;
using ClinicaApi.Seguranca;
using Microsoft.EntityFrameworkCore;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddOptions<AgendaOptions>()
    .Bind(builder.Configuration.GetSection("Agenda"))
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddDbContext<ClinicaDbContext>(o =>
    o.UseSqlite(builder.Configuration.GetConnectionString("Clinica")));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<AgendaService>();

// acesso da equipe: sessões e tentativas só em memória; passkeys e registro de segurança no banco
builder.Services.AddHttpContextAccessor();
builder.Services.AddSingleton<SessoesDoPainel>();
builder.Services.AddSingleton<ProtecaoLogin>();
builder.Services.AddSingleton<AcessoPainel>();
builder.Services.AddSingleton<DesafiosDePasskey>();
builder.Services.AddSingleton<TravaDoRegistro>();
builder.Services.AddSingleton(new ProvedorFido2(
    builder.Configuration.GetSection("Passkeys").Get<OpcoesDePasskeys>() ?? new(), builder.Environment.IsDevelopment()));
builder.Services.AddScoped<ServicoDePasskeys>();
builder.Services.AddScoped<RegistroDeSeguranca>();
builder.Services.AddHttpClient<IVerificadorDeSenhaVazada, VerificadorHaveIBeenPwned>(http =>
{
    http.BaseAddress = VerificadorHaveIBeenPwned.Endereco;
    http.Timeout = VerificadorHaveIBeenPwned.Espera;
    http.DefaultRequestHeaders.UserAgent.ParseAdd("acolher-api");
});

// limites de uso por visitante (rede de onde vem o pedido), só em memória
builder.Services.AddSingleton<Visitante>();
builder.Services.AddSingleton<LimiteDeReservas>();

builder.Services.Configure<NotificacaoOptions>(builder.Configuration.GetSection("Notificacao"));
builder.Services.AddHttpClient(EnvioDeAvisos.Cliente, c => c.Timeout = TimeSpan.FromSeconds(15));
builder.Services.AddSingleton<FilaDeAvisos>();
builder.Services.AddHostedService<EnvioDeAvisos>();

builder.Services.AddValidation();
builder.Services.AddProblemDetails();
builder.Services.ConfigureHttpJsonOptions(o =>
    // só os nomes: um número fora da lista passaria pelas regras de negócio
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false)));

builder.Services.AddOpenApi(o => o.AddDocumentTransformer((doc, _, _) =>
{
    doc.Info.Title = "Acolher · API de agendamento";
    doc.Info.Version = "v1";
    doc.Info.Description =
        "API de agendamento da clínica de psicologia fictícia Acolher (projeto de portfólio). " +
        "Todos os horários são locais da clínica (America/Sao_Paulo).";
    return Task.CompletedTask;
}));

builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy(ClinicaEndpoints.LimiteAgendamento, ctx => RateLimitPartition.GetFixedWindowLimiter(
        IpDoVisitante(ctx),
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = builder.Configuration.GetValue("Agenda:AgendamentosPorMinuto", 5),
            Window = TimeSpan.FromMinutes(1),
        }));
    // dificulta adivinhar a senha da equipe; além deste limite por IP, cada usuário bloqueia depois de 10 erros
    o.AddPolicy(PainelEndpoints.LimiteLogin, ctx => RateLimitPartition.GetFixedWindowLimiter(
        IpDoVisitante(ctx),
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = builder.Configuration.GetValue("Painel:TentativasPorMinuto", 5),
            Window = TimeSpan.FromMinutes(1),
        }));
    // desafios de passkey ficam guardados no servidor: o limite impede encher a memória
    o.AddPolicy(PainelEndpoints.LimiteDesafio, ctx => RateLimitPartition.GetFixedWindowLimiter(
        IpDoVisitante(ctx),
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = builder.Configuration.GetValue("Painel:DesafiosPorMinuto", 20),
            Window = TimeSpan.FromMinutes(1),
        }));

    static string IpDoVisitante(HttpContext ctx) => ctx.RequestServices.GetRequiredService<Visitante>().Chave(ctx);
});

var origens = builder.Configuration.GetSection("Cors:Origens").Get<string[]>() ?? [];
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins(origens)
    .WithHeaders("Content-Type", "Authorization", CodigoAcesso.Header)
    .WithMethods("GET", "POST", "DELETE")));

builder.Services.AddHealthChecks().AddDbContextCheck<ClinicaDbContext>();

var app = builder.Build();

// cria/atualiza o banco ao subir (SQLite local; em produção real seria um passo do deploy)
using (var escopo = app.Services.CreateScope())
{
    var db = escopo.ServiceProvider.GetRequiredService<ClinicaDbContext>();
    if (db.Database.IsRelational())
        await db.Database.MigrateAsync();

    // a corrente do registro de segurança precisa conferir do primeiro ao último evento
    var verificacao = await escopo.ServiceProvider.GetRequiredService<RegistroDeSeguranca>().VerificarAsync();
    if (!verificacao.Integro)
        app.Logger.LogError("O registro de segurança foi alterado ou tem buraco a partir do evento {Sequencia}.", verificacao.PrimeiraFalha);
}

// senhas fora do padrão (curtas, longas demais ou vazadas) são desligadas antes de a API atender
await using (var escopo = app.Services.CreateAsyncScope())
{
    await app.Services.GetRequiredService<AcessoPainel>()
        .PrepararAsync(escopo.ServiceProvider.GetRequiredService<IVerificadorDeSenhaVazada>());
}
if (app.Services.GetRequiredService<ProvedorFido2>().Fido is null)
    app.Logger.LogWarning("Passkeys desligadas: defina Passkeys__RpId e Passkeys__Origens__0 para usá-las.");

app.UsarCabecalhosDeSeguranca();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseCors();
app.UseRateLimiter();

app.MapOpenApi();
app.MapScalarApiReference("/docs", o => o
    .WithTitle("Acolher · API de agendamento")
    .WithDefaultHttpClient(ScalarTarget.Shell, ScalarClient.Curl)
    // página pública de portfólio: sem barra de ferramentas/anúncios, assistente de IA nem telemetria
    .HideDeveloperTools()
    .DisableDefaultFonts() // fontes do sistema: a página não busca nada fora da API
    .DisableAgent()
    .DisableMcp()
    .DisableTelemetry());
app.MapGet("/", () => Results.Redirect("/docs")).ExcludeFromDescription();
app.MapHealthChecks("/health");

app.MapClinica();
app.MapPainel();

app.Run();

public partial class Program;
