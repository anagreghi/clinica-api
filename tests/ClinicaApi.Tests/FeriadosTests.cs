using ClinicaApi.Dominio;

namespace ClinicaApi.Tests;

public class FeriadosTests
{
    [Theory]
    [InlineData(2024, 3, 31)]
    [InlineData(2025, 4, 20)]
    [InlineData(2026, 4, 5)]
    [InlineData(2027, 3, 28)]
    public void Pascoa_calcula_a_data_correta(int ano, int mes, int dia) =>
        Assert.Equal(new DateOnly(ano, mes, dia), Feriados.Pascoa(ano));

    [Theory]
    [InlineData(2026, 12, 25, "Natal")]
    [InlineData(2027, 2, 8, "Carnaval")]
    [InlineData(2027, 3, 26, "Sexta-feira Santa")]
    [InlineData(2027, 5, 27, "Corpus Christi")]
    public void Reconhece_feriados_fixos_e_moveis(int ano, int mes, int dia, string nome) =>
        Assert.Equal(nome, Feriados.Nome(new DateOnly(ano, mes, dia)));
}
