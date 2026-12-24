using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using ClinicaApi.Contratos;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ClinicaApi.Tests;

/// <summary>
/// A API com a administração, a Marina e o Rafael com senha. As senhas são geradas a cada teste:
/// têm o tamanho mínimo (15) e não são senhas de verdade.
/// </summary>
public sealed class Equipe : IDisposable
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public Equipe(Action<IWebHostBuilder>? configurar = null)
    {
        App = Api.WithWebHostBuilder(b =>
        {
            b.UseSetting("Painel:Senha", Senhas["adm"]);
            b.UseSetting("Painel:Senhas:marina", Senhas["marina"]);
            b.UseSetting("Painel:Senhas:rafael", Senhas["rafael"]);
            b.ConfigureLogging(l => l.AddProvider(Logs));
            configurar?.Invoke(b);
        });
    }

    public ApiFactory Api { get; } = new();
    public WebApplicationFactory<Program> App { get; }
    public LogsDeTeste Logs { get; } = new();

    public Dictionary<string, string> Senhas { get; } = new()
    {
        ["adm"] = Gerar("adm"),
        ["marina"] = Gerar("marina"),
        ["rafael"] = Gerar("rafael"),
    };

    public static string Gerar(string prefixo) => $"{prefixo}-{Guid.NewGuid():N}";

    /// <summary>Um navegador: guarda o próprio token e acessa por HTTPS.</summary>
    public HttpClient NovoAparelho() => App.CreateClient(new() { BaseAddress = new Uri("https://localhost") });

    public T Servico<T>(Func<IServiceProvider, T> usar)
    {
        using var escopo = App.Services.CreateScope();
        return usar(escopo.ServiceProvider);
    }

    public async Task<T> ServicoAsync<T>(Func<IServiceProvider, Task<T>> usar)
    {
        using var escopo = App.Services.CreateScope();
        return await usar(escopo.ServiceProvider);
    }

    public void Dispose()
    {
        App.Dispose();
        Api.Dispose();
    }
}

internal static class Aparelho
{
    public static Task<HttpResponseMessage> LoginAsync(this HttpClient http, string usuario, string senha) =>
        http.PostAsJsonAsync("/api/painel/login", new { usuario, senha });

    /// <summary>Entra e passa a usar o token nas chamadas seguintes.</summary>
    public static async Task<LoginResponse> EntrarAsync(this HttpClient http, Equipe equipe, string usuario)
    {
        var resposta = await http.LoginAsync(usuario, equipe.Senhas[usuario]);
        Assert.Equal(HttpStatusCode.OK, resposta.StatusCode);
        var login = (await resposta.Content.ReadFromJsonAsync<LoginResponse>(Equipe.Json))!;
        http.UsarToken(login.Token);
        return login;
    }

    public static void UsarToken(this HttpClient http, string? token) =>
        http.DefaultRequestHeaders.Authorization = token is null ? null : new AuthenticationHeaderValue("Bearer", token);

    public static Task<HttpResponseMessage> PostarAsync(this HttpClient http, string rota, object? corpo = null) =>
        corpo is null ? http.PostAsync(rota, null) : http.PostAsJsonAsync(rota, corpo, Equipe.Json);

    public static Task<HttpResponseMessage> ReautenticarAsync(this HttpClient http, string senha) =>
        http.PostarAsync("/api/painel/reautenticar", new ReautenticarRequest { Senha = senha });

    public static async Task<ProblemDetails> ProblemaAsync(this HttpResponseMessage resposta) =>
        (await resposta.Content.ReadFromJsonAsync<ProblemDetails>(Equipe.Json))!;

    public static async Task AssertReautenticacaoAsync(this HttpResponseMessage resposta)
    {
        Assert.Equal(HttpStatusCode.Unauthorized, resposta.StatusCode);
        var problema = await resposta.ProblemaAsync();
        Assert.Equal(TiposDeProblema.Reautenticacao, problema.Type);
        Assert.Equal(TiposDeProblema.Reautenticacao, problema.Extensions["codigo"]?.ToString());
    }
}

/// <summary>Guarda o que a API escreveu no log, para conferir avisos e o que nunca pode aparecer nele.</summary>
public sealed class LogsDeTeste : ILoggerProvider
{
    private readonly ConcurrentQueue<(LogLevel Nivel, string Texto)> _linhas = new();

    public IReadOnlyList<(LogLevel Nivel, string Texto)> Linhas => [.. _linhas];

    public string Tudo => string.Join('\n', _linhas.Select(l => l.Texto));

    public ILogger CreateLogger(string categoria) => new Registrador(this);

    public void Dispose() { }

    private sealed class Registrador(LogsDeTeste logs) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel nivel) => true;

        public void Log<TState>(LogLevel nivel, EventId id, TState estado, Exception? erro, Func<TState, Exception?, string> formatar) =>
            logs._linhas.Enqueue((nivel, formatar(estado, erro) + (erro is null ? "" : " " + erro)));
    }
}
