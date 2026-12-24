using ClinicaApi.Dados;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

namespace ClinicaApi.Tests;

/// <summary>Sobe a API em memória com banco SQLite isolado e relógio controlado.</summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    // quinta-feira, 10/12/2026, 9h em Brasília (UTC-3)
    public static readonly DateTimeOffset Inicio = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    // arquivo próprio por teste: cada requisição abre a sua conexão, como em produção
    // (uma SqliteConnection compartilhada não suporta requisições simultâneas)
    private readonly string _arquivo = Path.Combine(Path.GetTempPath(), $"clinica-teste-{Guid.NewGuid():N}.db");

    public FakeTimeProvider Relogio { get; } = new(Inicio);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Agenda:AgendamentosPorMinuto", "1000");
        builder.UseSetting("Agenda:AgendamentosPorDia", "1000");
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<ClinicaDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<ClinicaDbContext>>();
            services.AddDbContext<ClinicaDbContext>(o => o.UseSqlite($"Data Source={_arquivo};Pooling=False"));
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Relogio);
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        foreach (var sufixo in new[] { "", "-wal", "-shm" })
            File.Delete(_arquivo + sufixo);
    }
}
