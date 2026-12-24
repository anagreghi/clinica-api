using ClinicaApi.Dados;
using ClinicaApi.Seguranca;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

namespace ClinicaApi.Tests;

/// <summary>Sobe a API em memória com banco SQLite isolado e relógio controlado. Só dados fictícios.</summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    public const string RpId = "localhost";
    public const string Origem = "https://localhost";

    // quinta-feira, 10/12/2026, 9h em Brasília (UTC-3)
    public static readonly DateTimeOffset Inicio = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    // arquivo próprio por teste: cada requisição abre a sua conexão, como em produção
    // (uma SqliteConnection compartilhada não suporta requisições simultâneas)
    private readonly string _arquivo = Path.Combine(Path.GetTempPath(), $"clinica-teste-{Guid.NewGuid():N}.db");

    public FakeTimeProvider Relogio { get; } = new(Inicio);

    /// <summary>Substitui a consulta ao Have I Been Pwned: os testes não saem para a internet.</summary>
    public VazadasDeTeste Vazadas { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Agenda:AgendamentosPorMinuto", "1000");
        builder.UseSetting("Agenda:AgendamentosPorDia", "1000");
        // o limite por IP tem teste próprio; aqui ele sairia na frente do bloqueio por usuário
        builder.UseSetting("Painel:TentativasPorMinuto", "1000");
        builder.UseSetting("Painel:DesafiosPorMinuto", "1000");
        builder.UseSetting("Passkeys:RpId", RpId);
        builder.UseSetting("Passkeys:Origens:0", Origem);
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<ClinicaDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<ClinicaDbContext>>();
            services.AddDbContext<ClinicaDbContext>(o => o.UseSqlite($"Data Source={_arquivo};Pooling=False"));
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Relogio);
            services.RemoveAll<IVerificadorDeSenhaVazada>();
            services.AddSingleton<IVerificadorDeSenhaVazada>(Vazadas);
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        foreach (var sufixo in new[] { "", "-wal", "-shm" })
            File.Delete(_arquivo + sufixo);
    }
}

/// <summary>Senhas "vazadas" para os testes; nenhuma consulta sai para a internet.</summary>
public sealed class VazadasDeTeste : IVerificadorDeSenhaVazada
{
    /// <summary>Gerada a cada execução: o verificador de teste diz que ela vazou.</summary>
    public static readonly string SenhaVazada = $"vazada-{Guid.NewGuid():N}";

    public List<string> Consultadas { get; } = [];

    public Task<bool> EstaVazadaAsync(string senha, CancellationToken ct)
    {
        lock (Consultadas)
            Consultadas.Add(senha);
        return Task.FromResult(senha == SenhaVazada);
    }
}
