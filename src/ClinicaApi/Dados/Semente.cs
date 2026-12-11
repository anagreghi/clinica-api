using ClinicaApi.Dominio;
using Microsoft.EntityFrameworkCore;

namespace ClinicaApi.Dados;

/// <summary>Dados iniciais da clínica fictícia Acolher (os mesmos do site em Blazor).</summary>
internal static class Semente
{
    public static void Aplicar(ModelBuilder model)
    {
        model.Entity<Servico>().HasData(
            new Servico
            {
                Id = "individual", Ordem = 1, Nome = "Psicoterapia individual", DuracaoMinutos = 50, Valor = 180m, PermiteOnline = true,
                Descricao = "Espaço seguro para falar sobre ansiedade, autoestima, luto, relações e momentos de mudança.",
            },
            new Servico
            {
                Id = "casal", Ordem = 2, Nome = "Terapia de casal", DuracaoMinutos = 80, Valor = 260m, PermiteOnline = true,
                Descricao = "Ajuda para o casal melhorar a comunicação, lidar com conflitos e reconstruir acordos.",
            },
            new Servico
            {
                Id = "infantil", Ordem = 3, Nome = "Psicologia infantil", DuracaoMinutos = 50, Valor = 190m, PermiteOnline = false,
                Descricao = "Atendimento lúdico para crianças de 4 a 12 anos, com orientação contínua aos responsáveis.",
            },
            new Servico
            {
                Id = "avaliacao", Ordem = 4, Nome = "Avaliação psicológica", DuracaoMinutos = 90, Valor = 320m, PermiteOnline = false,
                Descricao = "Entrevista inicial do processo de avaliação, com testes padronizados e laudo ao final.",
            });

        model.Entity<Profissional>().HasData(
            new Profissional
            {
                Id = "marina", Nome = "Marina Costa", Registro = "CRP 08/00001", Abordagem = "Terapia Cognitivo-Comportamental",
                Bio = "Atende adultos e casais. Trabalha principalmente com ansiedade, estresse e relacionamentos.",
            },
            new Profissional
            {
                Id = "rafael", Nome = "Rafael Lima", Registro = "CRP 08/00002", Abordagem = "Psicanálise",
                Bio = "Atende adultos e adolescentes, em processos de autoconhecimento, luto e questões de identidade.",
            },
            new Profissional
            {
                Id = "beatriz", Nome = "Beatriz Nogueira", Registro = "CRP 08/00003",
                Abordagem = "Psicologia Infantil e Análise do Comportamento",
                Bio = "Atende crianças e orienta famílias em questões de desenvolvimento, escola e comportamento.",
            });

        model.Entity<ProfissionalServico>().HasData(
            new ProfissionalServico { ProfissionalId = "marina", ServicoId = "individual" },
            new ProfissionalServico { ProfissionalId = "marina", ServicoId = "casal" },
            new ProfissionalServico { ProfissionalId = "rafael", ServicoId = "individual" },
            new ProfissionalServico { ProfissionalId = "rafael", ServicoId = "avaliacao" },
            new ProfissionalServico { ProfissionalId = "beatriz", ServicoId = "infantil" },
            new ProfissionalServico { ProfissionalId = "beatriz", ServicoId = "avaliacao" },
            new ProfissionalServico { ProfissionalId = "beatriz", ServicoId = "individual" });

        var id = 0;
        JanelaAtendimento J(string profissional, DayOfWeek dia, int de, int ate) => new()
        {
            Id = ++id, ProfissionalId = profissional, Dia = dia, Inicio = new TimeOnly(de, 0), Fim = new TimeOnly(ate, 0),
        };

        model.Entity<JanelaAtendimento>().HasData(
            J("marina", DayOfWeek.Monday, 8, 12),
            J("marina", DayOfWeek.Wednesday, 8, 12),
            J("marina", DayOfWeek.Friday, 8, 12),
            J("marina", DayOfWeek.Monday, 14, 18),
            J("marina", DayOfWeek.Wednesday, 14, 18),
            J("rafael", DayOfWeek.Tuesday, 13, 20),
            J("rafael", DayOfWeek.Thursday, 13, 20),
            J("rafael", DayOfWeek.Saturday, 8, 12),
            J("beatriz", DayOfWeek.Monday, 8, 12),
            J("beatriz", DayOfWeek.Tuesday, 8, 12),
            J("beatriz", DayOfWeek.Thursday, 8, 12),
            J("beatriz", DayOfWeek.Friday, 14, 19));
    }
}
