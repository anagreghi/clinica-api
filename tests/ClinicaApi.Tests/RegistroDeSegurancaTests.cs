using System.Net;
using System.Net.Http.Json;
using ClinicaApi.Contratos;
using ClinicaApi.Dados;
using ClinicaApi.Seguranca;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ClinicaApi.Tests;

public sealed class RegistroDeSegurancaTests : IDisposable
{
    private const string Paciente = "Paciente Registro";
    private const string Email = "registro@teste.com";
    private const string Telefone = "(43) 98888-7777";

    private readonly Equipe _equipe = new();
    private readonly string _senhaErrada = Equipe.Gerar("digitada-errada");
    private readonly List<string> _tokens = [];

    public void Dispose() => _equipe.Dispose();

    private async Task GerarEventosAsync()
    {
        using var http = _equipe.NovoAparelho();
        await http.LoginAsync("marina", _senhaErrada);
        await http.LoginAsync("usuario.que.nao.existe", _equipe.Senhas["marina"]);
        _tokens.Add((await http.EntrarAsync(_equipe, "marina")).Token);

        var agendado = await http.PostAsJsonAsync("/api/agendamentos", new NovoAgendamentoRequest
        {
            ServicoId = "individual", ProfissionalId = "marina", Inicio = new(2026, 12, 14, 8, 0, 0), Nome = Paciente,
            Email = Email, Telefone = Telefone, ConsentimentoLgpd = true,
        }, Equipe.Json);
        var protocolo = (await agendado.Content.ReadFromJsonAsync<AgendamentoCriadoResponse>(Equipe.Json))!.Agendamento.Protocolo;
        await http.PostarAsync($"/api/painel/agendamentos/{protocolo}/cancelar");

        var bloqueio = await http.PostAsJsonAsync("/api/painel/bloqueios", new { de = "2026-12-16", ate = "2026-12-16" });
        var id = (await bloqueio.Content.ReadFromJsonAsync<BloqueioCriadoResponse>(Equipe.Json))!.Bloqueio.Id;
        await http.DeleteAsync($"/api/painel/bloqueios/{id}");
        await http.ReautenticarAsync(_equipe.Senhas["marina"]);
        await http.PostarAsync("/api/painel/sair");

        _tokens.Add((await http.EntrarAsync(_equipe, "marina")).Token);
        await http.PostarAsync("/api/painel/sair-de-todos");
    }

    private Task<T> ComBancoAsync<T>(Func<ClinicaDbContext, Task<T>> acao) =>
        _equipe.ServicoAsync(s => acao(s.GetRequiredService<ClinicaDbContext>()));

    private Task<ResultadoDaVerificacao> VerificarAsync() =>
        _equipe.ServicoAsync(s => s.GetRequiredService<RegistroDeSeguranca>().VerificarAsync());

    [Fact]
    public async Task Eventos_ficam_registrados_em_corrente_integra()
    {
        await GerarEventosAsync();
        var eventos = await ComBancoAsync(db => db.EventosDeSeguranca.OrderBy(e => e.Sequencia).ToListAsync());

        Assert.Equal(
            [TiposDeEvento.EntradaFalhou, TiposDeEvento.EntradaFalhou, TiposDeEvento.EntradaOk, TiposDeEvento.CancelamentoPelaClinica,
             TiposDeEvento.BloqueioDeAgendaCriado, TiposDeEvento.BloqueioDeAgendaRemovido, TiposDeEvento.Reautenticacao,
             TiposDeEvento.Saida, TiposDeEvento.EntradaOk, TiposDeEvento.SaidaDeTodos],
            eventos.Select(e => e.Tipo));
        Assert.Equal("marina", eventos[0].Usuario);
        Assert.Null(eventos[1].Usuario); // usuário inexistente não vai para o registro
        Assert.Equal(RegistroDeSeguranca.HashInicial, eventos[0].HashAnterior);
        for (var i = 1; i < eventos.Count; i++)
            Assert.Equal(eventos[i - 1].Hash, eventos[i].HashAnterior);

        var verificacao = await VerificarAsync();
        Assert.True(verificacao.Integro);
        Assert.Equal(eventos.Count, verificacao.Total);
    }

    [Fact]
    public async Task Bloqueio_de_acesso_fica_registrado()
    {
        using var http = _equipe.NovoAparelho();
        for (var i = 0; i < 10; i++)
            await http.LoginAsync("rafael", Equipe.Gerar("errada"));
        Assert.Contains(await ComBancoAsync(db => db.EventosDeSeguranca.ToListAsync()),
            e => e.Tipo == TiposDeEvento.AcessoBloqueado && e.Usuario == "rafael");
    }

    [Fact]
    public async Task Registro_nao_guarda_senha_token_nem_dados_do_paciente()
    {
        await GerarEventosAsync();
        var texto = string.Join('\n', await ComBancoAsync(db => db.EventosDeSeguranca
            .Select(e => e.Tipo + "|" + e.Usuario + "|" + e.Detalhe + "|" + e.Ip + "|" + e.Hash).ToListAsync()));

        foreach (var segredo in _tokens.Concat([_senhaErrada, _equipe.Senhas["marina"], "usuario.que.nao.existe", Paciente, Email, Telefone]))
            Assert.DoesNotContain(segredo, texto);
        Assert.DoesNotContain(_senhaErrada, _equipe.Logs.Tudo);
    }

    [Fact]
    public async Task Banco_recusa_alterar_ou_apagar_eventos()
    {
        await GerarEventosAsync();
        await Assert.ThrowsAsync<SqliteException>(() => ComBancoAsync(db =>
            db.Database.ExecuteSqlRawAsync("UPDATE EventosDeSeguranca SET Tipo = 'nada' WHERE Sequencia = 1")));
        await Assert.ThrowsAsync<SqliteException>(() => ComBancoAsync(db =>
            db.Database.ExecuteSqlRawAsync("DELETE FROM EventosDeSeguranca WHERE Sequencia = 2")));
        Assert.True((await VerificarAsync()).Integro);
    }

    [Theory]
    [InlineData("UPDATE EventosDeSeguranca SET Detalhe = 'adulterado' WHERE Sequencia = 3", 3)]
    [InlineData("DELETE FROM EventosDeSeguranca WHERE Sequencia = 2", 2)]
    [InlineData("UPDATE EventosDeSeguranca SET Usuario = 'adm' WHERE Sequencia = 5", 5)]
    public async Task Adulteracao_por_fora_e_detectada(string adulteracao, long primeiraFalha)
    {
        await GerarEventosAsync();
        // quem tem acesso ao arquivo do banco pode tirar os gatilhos; a corrente denuncia mesmo assim
        await ComBancoAsync(async db =>
        {
            await db.Database.ExecuteSqlRawAsync("DROP TRIGGER EventosDeSeguranca_SemAlteracao");
            await db.Database.ExecuteSqlRawAsync("DROP TRIGGER EventosDeSeguranca_SemExclusao");
            return await db.Database.ExecuteSqlRawAsync(adulteracao);
        });

        var verificacao = await VerificarAsync();
        Assert.False(verificacao.Integro);
        Assert.Equal(primeiraFalha, verificacao.PrimeiraFalha);

        // a rota da administração mostra a corrente quebrada
        using var adm = _equipe.NovoAparelho();
        await adm.EntrarAsync(_equipe, "adm");
        Assert.False((await adm.GetFromJsonAsync<RegistroDeSegurancaResponse>("/api/painel/registro", Equipe.Json))!.Integro);

        // e a próxima subida da API avisa no log, com o mesmo banco
        var logs = new LogsDeTeste();
        using var reiniciada = _equipe.Api.WithWebHostBuilder(b => b.ConfigureLogging(l => l.AddProvider(logs)));
        reiniciada.CreateClient().Dispose();
        Assert.Contains(logs.Linhas, l => l.Nivel == LogLevel.Error && l.Texto.Contains("registro de segurança"));
    }

    [Fact]
    public async Task So_a_administracao_ve_o_registro()
    {
        await GerarEventosAsync();
        using var marina = _equipe.NovoAparelho();
        await marina.EntrarAsync(_equipe, "marina");
        Assert.Equal(HttpStatusCode.Forbidden, (await marina.GetAsync("/api/painel/registro")).StatusCode);

        using var adm = _equipe.NovoAparelho();
        await adm.EntrarAsync(_equipe, "adm");
        var registro = (await adm.GetFromJsonAsync<RegistroDeSegurancaResponse>("/api/painel/registro?quantidade=3", Equipe.Json))!;
        Assert.True(registro.Integro);
        Assert.Equal(3, registro.Eventos.Count);
        Assert.Equal(TiposDeEvento.EntradaOk, registro.Eventos[0].Tipo); // o mais recente: a entrada da adm
        Assert.Equal("adm", registro.Eventos[0].Usuario);
        Assert.True(registro.Eventos[0].Sequencia > registro.Eventos[1].Sequencia);

        using var anonimo = _equipe.NovoAparelho();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonimo.GetAsync("/api/painel/registro")).StatusCode);
    }
}
