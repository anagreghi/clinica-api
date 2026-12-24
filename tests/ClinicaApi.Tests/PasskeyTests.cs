using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ClinicaApi.Contratos;
using ClinicaApi.Dados;
using ClinicaApi.Dominio;
using ClinicaApi.Painel;
using ClinicaApi.Protecao;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ClinicaApi.Tests;

public sealed class PasskeyTests : IDisposable
{
    private const string Agenda = "/api/painel/agendamentos";

    private readonly Equipe _equipe = new();
    private readonly AutenticadorDeSoftware _autenticador = new();

    public void Dispose()
    {
        _autenticador.Dispose();
        _equipe.Dispose();
    }

    private static void Confere(HttpStatusCode esperado, HttpResponseMessage resposta) => Assert.Equal(esperado, resposta.StatusCode);

    private static async Task<PasskeyOpcoesResponse> OpcoesAsync(HttpResponseMessage resposta)
    {
        Confere(HttpStatusCode.OK, resposta);
        return (await resposta.Content.ReadFromJsonAsync<PasskeyOpcoesResponse>(Equipe.Json))!;
    }

    private static async Task<HttpResponseMessage> CadastrarAsync(HttpClient http, AutenticadorDeSoftware autenticador, string nome = "celular")
    {
        var desafio = await OpcoesAsync(await http.PostarAsync("/api/painel/passkeys/opcoes"));
        return await http.PostarAsync("/api/painel/passkeys",
            new PasskeyCadastrarRequest { Id = desafio.Id, Nome = nome, Resposta = autenticador.Criar(desafio.Opcoes) });
    }

    private LoginResponse? _ultimoLogin;

    private async Task<HttpResponseMessage> EntrarComPasskeyAsync(HttpClient http, AutenticadorDeSoftware autenticador)
    {
        var desafio = await OpcoesAsync(await http.PostarAsync("/api/painel/passkeys/entrar/opcoes"));
        var resposta = await http.PostarAsync("/api/painel/passkeys/entrar",
            new PasskeyRespostaRequest { Id = desafio.Id, Resposta = autenticador.Usar(desafio.Opcoes) });
        if (resposta.IsSuccessStatusCode)
        {
            _ultimoLogin = JsonSerializer.Deserialize<LoginResponse>(await resposta.Content.ReadAsStringAsync(), Equipe.Json);
            http.UsarToken(_ultimoLogin!.Token);
        }
        return resposta;
    }

    private async Task<HttpClient> MarinaComPasskeyAsync()
    {
        var http = _equipe.NovoAparelho();
        await http.EntrarAsync(_equipe, "marina");
        Confere(HttpStatusCode.Created, await CadastrarAsync(http, _autenticador));
        return http;
    }

    [Fact]
    public async Task Opcoes_de_cadastro_trazem_o_rp_id_e_exigem_verificacao_do_usuario_e_credencial_descobrivel()
    {
        using var http = _equipe.NovoAparelho();
        await http.EntrarAsync(_equipe, "marina");
        var desafio = await OpcoesAsync(await http.PostarAsync("/api/painel/passkeys/opcoes"));

        using var json = JsonDocument.Parse(desafio.Opcoes);
        var raiz = json.RootElement;
        Assert.Equal(ApiFactory.RpId, raiz.GetProperty("rp").GetProperty("id").GetString());
        var selecao = raiz.GetProperty("authenticatorSelection");
        Assert.Equal("required", selecao.GetProperty("userVerification").GetString());
        Assert.Equal("required", selecao.GetProperty("residentKey").GetString());
        Assert.Equal("none", raiz.GetProperty("attestation").GetString());
        // o identificador da pessoa no WebAuthn é aleatório, não o nome de usuário
        Assert.Equal(32, B64.Ler(raiz.GetProperty("user").GetProperty("id").GetString()!).Length);
        Assert.True(B64.Ler(raiz.GetProperty("challenge").GetString()!).Length >= 16);
    }

    [Fact]
    public async Task Opcoes_de_entrada_trazem_o_rp_id_e_exigem_verificacao_do_usuario()
    {
        using var http = _equipe.NovoAparelho();
        var desafio = await OpcoesAsync(await http.PostarAsync("/api/painel/passkeys/entrar/opcoes"));
        using var json = JsonDocument.Parse(desafio.Opcoes);
        Assert.Equal(ApiFactory.RpId, json.RootElement.GetProperty("rpId").GetString());
        Assert.Equal("required", json.RootElement.GetProperty("userVerification").GetString());
        Assert.Equal(0, json.RootElement.TryGetProperty("allowCredentials", out var lista) ? lista.GetArrayLength() : 0);
    }

    [Fact]
    public async Task Cadastro_exige_sessao()
    {
        using var http = _equipe.NovoAparelho();
        Confere(HttpStatusCode.Unauthorized, await http.PostarAsync("/api/painel/passkeys/opcoes"));
        Confere(HttpStatusCode.Unauthorized, await http.GetAsync("/api/painel/passkeys"));
    }

    [Fact]
    public async Task Cadastra_entra_confirma_a_identidade_e_remove()
    {
        using var http = _equipe.NovoAparelho();
        await http.EntrarAsync(_equipe, "marina");
        var cadastro = await CadastrarAsync(http, _autenticador);
        Confere(HttpStatusCode.Created, cadastro);
        var criada = (await cadastro.Content.ReadFromJsonAsync<PasskeyResponse>(Equipe.Json))!;
        Assert.Equal("celular", criada.Nome);

        // outro aparelho entra sem digitar usuário nem senha
        using var outro = _equipe.NovoAparelho();
        Confere(HttpStatusCode.OK, await EntrarComPasskeyAsync(outro, _autenticador));
        var login = _ultimoLogin!;
        Assert.Equal(("marina", "marina", MetodosDeEntrada.Passkey), (login.Usuario, login.ProfissionalId, login.Metodo));
        Confere(HttpStatusCode.OK, await outro.GetAsync(Agenda));
        Assert.NotNull(Assert.Single((await outro.GetFromJsonAsync<List<PasskeyResponse>>("/api/painel/passkeys", Equipe.Json))!).UsadaEmUtc);

        // depois de 11 minutos, remover pede confirmação; a passkey confirma sem criar sessão nova
        _equipe.Api.Relogio.Advance(TimeSpan.FromMinutes(11));
        await (await outro.DeleteAsync($"/api/painel/passkeys/{criada.Id}")).AssertReautenticacaoAsync();
        var desafio = await OpcoesAsync(await outro.PostarAsync("/api/painel/passkeys/reautenticar/opcoes"));
        using (var json = JsonDocument.Parse(desafio.Opcoes))
            Assert.Equal(B64.Escrever(_autenticador.IdDaCredencial),
                json.RootElement.GetProperty("allowCredentials")[0].GetProperty("id").GetString());
        var reautenticacao = await outro.PostarAsync("/api/painel/passkeys/reautenticar",
            new PasskeyRespostaRequest { Id = desafio.Id, Resposta = _autenticador.Usar(desafio.Opcoes) });
        Confere(HttpStatusCode.NoContent, reautenticacao);
        Assert.Equal(2, _equipe.App.Services.GetRequiredService<SessoesDoPainel>().Ativas("marina"));
        Confere(HttpStatusCode.NoContent, await outro.DeleteAsync($"/api/painel/passkeys/{criada.Id}"));

        // removida, não entra mais
        using var terceiro = _equipe.NovoAparelho();
        Confere(HttpStatusCode.Unauthorized, await EntrarComPasskeyAsync(terceiro, _autenticador));
    }

    [Fact]
    public async Task Autenticador_sem_verificacao_do_usuario_e_recusado()
    {
        using var http = _equipe.NovoAparelho();
        await http.EntrarAsync(_equipe, "marina");
        _autenticador.VerificaUsuario = false;
        Confere(HttpStatusCode.BadRequest, await CadastrarAsync(http, _autenticador));

        _autenticador.VerificaUsuario = true;
        Confere(HttpStatusCode.Created, await CadastrarAsync(http, _autenticador));
        _autenticador.VerificaUsuario = false;
        using var outro = _equipe.NovoAparelho();
        Confere(HttpStatusCode.Unauthorized, await EntrarComPasskeyAsync(outro, _autenticador));
        Confere(HttpStatusCode.Unauthorized, await outro.GetAsync(Agenda));
    }

    [Fact]
    public async Task Resposta_de_outra_origem_ou_de_outro_rp_id_e_recusada()
    {
        using var marina = await MarinaComPasskeyAsync();
        using var outro = _equipe.NovoAparelho();

        async Task<HttpResponseMessage> TentarAsync(string? rpId = null)
        {
            var d = await OpcoesAsync(await outro.PostarAsync("/api/painel/passkeys/entrar/opcoes"));
            return await outro.PostarAsync("/api/painel/passkeys/entrar",
                new PasskeyRespostaRequest { Id = d.Id, Resposta = _autenticador.Usar(d.Opcoes, rpId) });
        }

        // site falso: a origem não confere
        _autenticador.Origem = "https://acolher-falso.exemplo";
        Confere(HttpStatusCode.Unauthorized, await TentarAsync());
        _autenticador.Origem = ApiFactory.Origem;
        // assinatura feita para outro domínio (RP ID)
        Confere(HttpStatusCode.Unauthorized, await TentarAsync(rpId: "acolher-falso.exemplo"));
        Confere(HttpStatusCode.OK, await TentarAsync());
    }

    [Fact]
    public async Task Desafio_reusado_vencido_ou_de_outra_finalidade_e_recusado()
    {
        using var marina = await MarinaComPasskeyAsync();

        // o mesmo desafio não vale duas vezes
        using var outro = _equipe.NovoAparelho();
        var desafio = await OpcoesAsync(await outro.PostarAsync("/api/painel/passkeys/entrar/opcoes"));
        var pedido = new PasskeyRespostaRequest { Id = desafio.Id, Resposta = _autenticador.Usar(desafio.Opcoes) };
        Confere(HttpStatusCode.OK, await outro.PostarAsync("/api/painel/passkeys/entrar", pedido));
        using var copia = _equipe.NovoAparelho();
        Confere(HttpStatusCode.Unauthorized, await copia.PostarAsync("/api/painel/passkeys/entrar", pedido));

        // vence em 5 minutos
        var velho = await OpcoesAsync(await copia.PostarAsync("/api/painel/passkeys/entrar/opcoes"));
        _equipe.Api.Relogio.Advance(DesafiosDePasskey.Validade + TimeSpan.FromSeconds(1));
        Confere(HttpStatusCode.Unauthorized, await copia.PostarAsync("/api/painel/passkeys/entrar",
            new PasskeyRespostaRequest { Id = velho.Id, Resposta = _autenticador.Usar(velho.Opcoes) }));

        // desafio de confirmação de identidade não serve para entrar
        await marina.EntrarAsync(_equipe, "marina");
        var deReautenticacao = await OpcoesAsync(await marina.PostarAsync("/api/painel/passkeys/reautenticar/opcoes"));
        Confere(HttpStatusCode.Unauthorized, await copia.PostarAsync("/api/painel/passkeys/entrar",
            new PasskeyRespostaRequest { Id = deReautenticacao.Id, Resposta = _autenticador.Usar(deReautenticacao.Opcoes) }));
        Confere(HttpStatusCode.Unauthorized, await copia.GetAsync(Agenda));
    }

    [Fact]
    public async Task Passkey_continua_entrando_com_a_senha_bloqueada()
    {
        using var marina = await MarinaComPasskeyAsync();
        using var http = _equipe.NovoAparelho();
        for (var i = 0; i < ProtecaoLogin.MaximoDeErros; i++)
            await http.LoginAsync("marina", Equipe.Gerar("errada"));
        Confere(HttpStatusCode.TooManyRequests, await http.LoginAsync("marina", _equipe.Senhas["marina"]));

        Confere(HttpStatusCode.OK, await EntrarComPasskeyAsync(http, _autenticador));
        Confere(HttpStatusCode.OK, await http.GetAsync(Agenda));
    }

    [Fact]
    public async Task Nao_lista_nem_remove_passkey_de_outra_pessoa()
    {
        using var marina = await MarinaComPasskeyAsync();
        var daMarina = Assert.Single((await marina.GetFromJsonAsync<List<PasskeyResponse>>("/api/painel/passkeys", Equipe.Json))!).Id;

        using var rafael = _equipe.NovoAparelho();
        await rafael.EntrarAsync(_equipe, "rafael");
        Assert.Empty((await rafael.GetFromJsonAsync<List<PasskeyResponse>>("/api/painel/passkeys", Equipe.Json))!);
        Confere(HttpStatusCode.NotFound, await rafael.DeleteAsync($"/api/painel/passkeys/{daMarina}"));
        // nem a administração remove a passkey de outra pessoa
        using var adm = _equipe.NovoAparelho();
        await adm.EntrarAsync(_equipe, "adm");
        Confere(HttpStatusCode.NotFound, await adm.DeleteAsync($"/api/painel/passkeys/{daMarina}"));

        Assert.True(await _equipe.ServicoAsync(s => s.GetRequiredService<ClinicaDbContext>().Passkeys.AnyAsync(p => p.Id == daMarina)));
    }

    [Fact]
    public async Task Passkey_de_outra_pessoa_nao_confirma_a_identidade()
    {
        using var marina = await MarinaComPasskeyAsync();
        using var rafael = _equipe.NovoAparelho();
        await rafael.EntrarAsync(_equipe, "rafael");
        using var doRafael = new AutenticadorDeSoftware();
        Confere(HttpStatusCode.Created, await CadastrarAsync(rafael, doRafael));

        var desafio = await OpcoesAsync(await rafael.PostarAsync("/api/painel/passkeys/reautenticar/opcoes"));
        Confere(HttpStatusCode.BadRequest, await rafael.PostarAsync("/api/painel/passkeys/reautenticar",
            new PasskeyRespostaRequest { Id = desafio.Id, Resposta = _autenticador.Usar(desafio.Opcoes) }));
    }

    [Fact]
    public async Task Sem_senha_configurada_a_passkey_deixa_de_valer()
    {
        using var marina = await MarinaComPasskeyAsync();

        // mesmo banco, sem Painel:Senhas:marina: quem administra o servidor tira o acesso apagando a variável
        using var semMarina = _equipe.Api.WithWebHostBuilder(b => b
            .UseSetting("Painel:Senhas:rafael", _equipe.Senhas["rafael"]));
        using var http = semMarina.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        Confere(HttpStatusCode.Unauthorized, await EntrarComPasskeyAsync(http, _autenticador));
    }

    [Fact]
    public async Task Sem_rp_id_as_passkeys_respondem_503_e_a_senha_continua()
    {
        using var equipe = new Equipe(b => b.UseSetting("Passkeys:RpId", ""));
        using var http = equipe.NovoAparelho();
        var resposta = await http.PostarAsync("/api/painel/passkeys/entrar/opcoes");
        Confere(HttpStatusCode.ServiceUnavailable, resposta);
        Assert.Contains("senha", (await resposta.ProblemaAsync()).Detail);

        await http.EntrarAsync(equipe, "marina");
        Confere(HttpStatusCode.ServiceUnavailable, await http.PostarAsync("/api/painel/passkeys/opcoes"));
        Assert.Contains(equipe.Logs.Linhas, l => l.Texto.Contains("Passkeys desligadas"));
    }

    [Fact]
    public async Task Passkey_fica_no_banco_so_com_a_chave_publica()
    {
        using var marina = await MarinaComPasskeyAsync();
        var guardada = await _equipe.ServicoAsync(s => s.GetRequiredService<ClinicaDbContext>().Passkeys.SingleAsync());

        Assert.Equal("marina", guardada.Usuario);
        Assert.Equal(_autenticador.IdDaCredencial, guardada.IdDaCredencial);
        Assert.Equal(32, guardada.IdDoUsuarioWebAuthn.Length);
        Assert.Equal("internal", guardada.Transportes);
        Assert.NotEmpty(guardada.ChavePublica);
    }
}
