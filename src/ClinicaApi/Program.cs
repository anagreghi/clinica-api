using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using ClinicaApi.Agenda;
using ClinicaApi.Dados;
using ClinicaApi.Endpoints;
using ClinicaApi.Notificacoes;
using ClinicaApi.Painel;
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
builder.Services.AddDataProtection();
builder.Services.AddSingleton<AcessoPainel>();

builder.Services.Configure<NotificacaoOptions>(builder.Configuration.GetSection("Notificacao"));
builder.Services.AddHttpClient(EnvioDeAvisos.Cliente, c => c.Timeout = TimeSpan.FromSeconds(15));
builder.Services.AddSingleton<FilaDeAvisos>();
builder.Services.AddHostedService<EnvioDeAvisos>();

builder.Services.AddValidation();
builder.Services.AddProblemDetails();
builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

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
    // dificulta adivinhar a senha da equipe
    o.AddPolicy(PainelEndpoints.LimiteLogin, ctx => RateLimitPartition.GetFixedWindowLimiter(
        IpDoVisitante(ctx),
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromMinutes(1) }));

    // atrás de um proxy todos chegam com o IP dele; Proxy:HeaderIp diz em que header vem o IP do visitante.
    // Só configure um header que o próprio proxy sobrescreva, senão o visitante pode forjá-lo.
    string IpDoVisitante(HttpContext ctx) =>
        builder.Configuration["Proxy:HeaderIp"] is { Length: > 0 } header && ctx.Request.Headers[header].FirstOrDefault() is { Length: > 0 } ip
            ? ip
            : ctx.Connection.RemoteIpAddress?.ToString() ?? "desconhecido";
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
}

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
    .DisableAgent()
    .DisableMcp()
    .DisableTelemetry());
app.MapGet("/", () => Results.Redirect("/docs")).ExcludeFromDescription();
app.MapHealthChecks("/health");

app.MapClinica();
app.MapPainel();

app.Run();

public partial class Program;
