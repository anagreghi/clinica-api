using ClinicaApi.Dominio;
using Microsoft.EntityFrameworkCore;

namespace ClinicaApi.Dados;

public sealed class ClinicaDbContext(DbContextOptions<ClinicaDbContext> options) : DbContext(options)
{
    public DbSet<Servico> Servicos => Set<Servico>();
    public DbSet<Profissional> Profissionais => Set<Profissional>();
    public DbSet<Bloqueio> Bloqueios => Set<Bloqueio>();
    public DbSet<Agendamento> Agendamentos => Set<Agendamento>();
    public DbSet<Passkey> Passkeys => Set<Passkey>();
    public DbSet<EventoDeSeguranca> EventosDeSeguranca => Set<EventoDeSeguranca>();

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

        model.Entity<Passkey>(e =>
        {
            e.Property(p => p.Usuario).HasMaxLength(30);
            e.HasIndex(p => p.Usuario);
            e.Property(p => p.Nome).HasMaxLength(60);
            e.Property(p => p.IdDaCredencial).HasMaxLength(1023);
            e.HasIndex(p => p.IdDaCredencial).IsUnique();
            e.Property(p => p.IdDoUsuarioWebAuthn).HasMaxLength(64);
            e.Property(p => p.Transportes).HasMaxLength(100);
        });

        // só-inclusão: os gatilhos que recusam UPDATE e DELETE estão na migração SegurancaPasskeysERegistro
        model.Entity<EventoDeSeguranca>(e =>
        {
            e.HasIndex(x => x.Sequencia).IsUnique();
            e.HasIndex(x => x.HashAnterior).IsUnique(); // a corrente não pode ter bifurcação
            e.Property(x => x.Tipo).HasMaxLength(40);
            e.Property(x => x.Usuario).HasMaxLength(30);
            e.Property(x => x.Ip).HasMaxLength(45);
            e.Property(x => x.Detalhe).HasMaxLength(100);
            e.Property(x => x.HashAnterior).HasMaxLength(64);
            e.Property(x => x.Hash).HasMaxLength(64);
        });

        Semente.Aplicar(model);
    }
}
