using ClinicaApi.Agenda;

namespace ClinicaApi.Tests;

public class CodigoAcessoTests
{
    [Fact]
    public void Gera_codigos_de_8_caracteres_sem_simbolos_ambiguos()
    {
        var codigos = Enumerable.Range(0, 200).Select(_ => CodigoAcesso.Gerar()).ToList();
        Assert.All(codigos, c => Assert.Equal(8, c.Length));
        Assert.All(codigos, c => Assert.DoesNotContain(c, ch => "0O1IL".Contains(ch)));
        Assert.True(codigos.Distinct().Count() > 195);
    }

    [Fact]
    public void Confere_ignorando_maiusculas_e_espacos()
    {
        var hash = CodigoAcesso.Hash("ABCD2345");
        Assert.True(CodigoAcesso.Confere(" abcd2345 ", hash));
        Assert.False(CodigoAcesso.Confere("ABCD2346", hash));
        Assert.False(CodigoAcesso.Confere(null, hash));
    }
}
