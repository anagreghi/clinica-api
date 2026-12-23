using ClinicaApi.Dominio;
using Microsoft.EntityFrameworkCore;

namespace ClinicaApi.Dados;

public sealed class ClinicaDbContext(DbContextOptions<ClinicaDbContext> options) : DbContext(options)
{
    public DbSet<Servico> Servicos => Set<Servico>();
    public DbSet<Profissional> Profissionais => Set<Profissional>();
    public DbSet<Bloqueio> Bloqueios => Set<Bloqueio>();
    public DbSet<Agendamento> Agendamentos => Set<Agendamento>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Servico>(e =>
        {
            e.Property(s => s.Id).HasMaxLength(30);
            e.Property(s => s.Nome).HasMaxLength(80);
            e.Property(s => s.Descricao).HasMaxLength(300);
            e.Property(s => s.Valor).HasPrecision(10, 2);
        });

        model.Entity<Profissional>(e =>
        {
            e.Property(p => p.Id).HasMaxLength(30);
            e.Property(p => p.Nome).HasMaxLength(100);
            e.HasMany(p => p.Janelas).WithOne().HasForeignKey(j => j.ProfissionalId);
            e.HasMany(p => p.Servicos).WithOne().HasForeignKey(ps => ps.ProfissionalId);
        });

        model.Entity<ProfissionalServico>(e =>
        {
            e.HasKey(ps => new { ps.ProfissionalId, ps.ServicoId });
            e.HasOne<Servico>().WithMany().HasForeignKey(ps => ps.ServicoId);
        });

        model.Entity<Bloqueio>(e =>
        {
            e.HasOne<Profissional>().WithMany().HasForeignKey(b => b.ProfissionalId);
            e.HasIndex(b => new { b.ProfissionalId, b.Ate });
        });

        model.Entity<Agendamento>(e =>
        {
            e.Property(a => a.Protocolo).HasMaxLength(20);
            e.HasIndex(a => a.Protocolo).IsUnique();
            e.Property(a => a.Modalidade).HasConversion<string>().HasMaxLength(20);
            e.Property(a => a.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(a => a.NomePaciente).HasMaxLength(100);
            e.Property(a => a.Email).HasMaxLength(200);
            e.Property(a => a.Telefone).HasMaxLength(20);
            e.Property(a => a.Mensagem).HasMaxLength(500);

            // última barreira contra reserva dupla: um profissional não tem duas sessões
            // confirmadas começando no mesmo horário
            e.HasIndex(a => new { a.ProfissionalId, a.Inicio })
                .IsUnique()
                .HasFilter("\"Status\" = 'Confirmado'");
        });

        Semente.Aplicar(model);
    }
}
