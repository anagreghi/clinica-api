using ClinicaApi.Contratos;
using ClinicaApi.Painel;
using ClinicaApi.Protecao;
using ClinicaApi.Seguranca;
using Microsoft.AspNetCore.Http.HttpResults;

namespace ClinicaApi.Endpoints;

/// <summary>Entrada, saída, reautenticação, passkeys e registro de segurança do painel da equipe.</summary>
public static class AcessoPainelEndpoints
{
    private const string Incorretos = "Usuário ou senha incorretos.";
    private const string Bloqueado =
        "Muitas tentativas. Por segurança, a entrada com senha deste usuário está bloqueada por 15 minutos. " +
        "Quem tem passkey pode entrar com ela.";
    private const string SemPasskeys = "O login com passkey ainda não foi configurado neste servidor. Entre com a senha.";

    /// <param name="painel">Grupo <c>/api/painel</c>, sem exigência de login.</param>
    /// <param name="protegido">Grupo que já conferiu a sessão.</param>
    public static void MapAcessoPainel(this RouteGroupBuilder painel, RouteGroupBuilder protegido)
    {
        painel.MapPost("/login", Entrar)
            .RequireRateLimiting(PainelEndpoints.LimiteLogin)
            .WithSummary("Troca usuário e senha por um token")
            .WithDescription("O usuário é `adm` ou o id do profissional. Envie o token nas outras rotas do painel: " +
                             "`Authorization: Bearer {token}`. A sessão vence com 15 minutos sem uso e, em qualquer caso, " +
                             "12 horas depois da entrada. Depois de 10 senhas erradas em 15 minutos, a entrada com senha " +
                             "do usuário fica bloqueada por 15 minutos (429), com a mesma resposta para usuário inexistente.");

        painel.MapPost("/passkeys/entrar/opcoes", OpcoesDeEntrada)
            .RequireRateLimiting(PainelEndpoints.LimiteDesafio)
            .WithSummary("Desafio para entrar com passkey, sem digitar o usuário");

        painel.MapPost("/passkeys/entrar", EntrarComPasskey)
            .RequireRateLimiting(PainelEndpoints.LimiteLogin)
            .WithSummary("Entra com a resposta da passkey e recebe o token");

        protegido.MapPost("/sair", Sair)
            .WithSummary("Encerra a sessão atual");

        protegido.MapPost("/sair-de-todos", SairDeTodos)
            .ExigirAutenticacaoRecente()
            .WithSummary("Encerra todas as sessões do usuário, inclusive a atual")
            .WithDescription("Exige senha ou passkey confirmada nos últimos 10 minutos.");

        protegido.MapPost("/reautenticar", Reautenticar)
            .RequireRateLimiting(PainelEndpoints.LimiteLogin)
            .WithSummary("Confirma a identidade com a senha antes de uma ação sensível, sem criar sessão nova");

        protegido.MapPost("/passkeys/reautenticar/opcoes", OpcoesDeReautenticacao)
            .RequireRateLimiting(PainelEndpoints.LimiteDesafio)
            .WithSummary("Desafio para confirmar a identidade com uma passkey já cadastrada");

        protegido.MapPost("/passkeys/reautenticar", ReautenticarComPasskey)
            .RequireRateLimiting(PainelEndpoints.LimiteLogin)
            .WithSummary("Confirma a identidade com a passkey antes de uma ação sensível, sem criar sessão nova");

        protegido.MapGet("/passkeys", ListarPasskeys)
            .WithSummary("Minhas passkeys");

        protegido.MapPost("/passkeys/opcoes", OpcoesDeCadastro)
            .ExigirAutenticacaoRecente()
            .RequireRateLimiting(PainelEndpoints.LimiteDesafio)
            .WithSummary("Desafio para cadastrar uma passkey")
            .WithDescription("Exige senha ou passkey confirmada nos últimos 10 minutos.");

        protegido.MapPost("/passkeys", CadastrarPasskey)
            .ExigirAutenticacaoRecente()
            .WithSummary("Cadastra a passkey criada pelo navegador");

        protegido.MapDelete("/passkeys/{id:int}", RemoverPasskey)
            .ExigirAutenticacaoRecente()
            .WithSummary("Remove uma das minhas passkeys")
            .WithDescription("Passkey de outra pessoa responde 404, como se não existisse.");

        protegido.MapGet("/registro", Registro)
            .WithSummary("Últimos eventos do registro de segurança (só a administração)")
            .WithDescription("Confere a corrente de hashes inteira e devolve os eventos mais recentes primeiro.");
    }

    private static SessaoPainel SessaoDe(HttpContext http) => (SessaoPainel)http.Items[typeof(SessaoPainel)]!;

    private static async Task<Results<Ok<LoginResponse>, ProblemHttpResult>> Entrar(
        LoginRequest pedido, AcessoPainel acesso, SessoesDoPainel sessoes, RegistroDeSeguranca registro, CancellationToken ct)
    {
        var conferencia = acesso.Conferir(pedido.Usuario, pedido.Senha!);
        // o usuário digitado só vai para o registro se existir: às vezes é a senha digitada no campo errado
        var quem = conferencia.Usuario?.Usuario;
        switch (conferencia.Resultado)
        {
            case ResultadoDaSenha.Incorreta:
                await registro.RegistrarAsync(TiposDeEvento.EntradaFalhou, quem, quem is null ? "usuário desconhecido" : "senha incorreta", ct);
                return TypedResults.Problem(Incorretos, statusCode: StatusCodes.Status401Unauthorized);
            case ResultadoDaSenha.Bloqueada:
                await registro.RegistrarAsync(TiposDeEvento.EntradaFalhou, quem, "senha bloqueada", ct);
                if (conferencia.BloqueouAgora)
                    await registro.RegistrarAsync(TiposDeEvento.AcessoBloqueado, quem,
                        $"{ProtecaoLogin.MaximoDeErros} senhas erradas em 15 min", ct);
                return TypedResults.Problem(Bloqueado, statusCode: StatusCodes.Status429TooManyRequests);
        }

        await registro.RegistrarAsync(TiposDeEvento.EntradaOk, quem, MetodosDeEntrada.Senha, ct);
        return TypedResults.Ok(NovaSessao(sessoes, conferencia.Usuario!, MetodosDeEntrada.Senha));
    }

    private static async Task<NoContent> Sair(SessoesDoPainel sessoes, RegistroDeSeguranca registro, HttpContext http, CancellationToken ct)
    {
        var sessao = SessaoDe(http);
        sessoes.Encerrar(sessao.Chave);
        await registro.RegistrarAsync(TiposDeEvento.Saida, sessao.Usuario.Usuario, ct: ct);
        return TypedResults.NoContent();
    }

    private static async Task<NoContent> SairDeTodos(SessoesDoPainel sessoes, RegistroDeSeguranca registro, HttpContext http, CancellationToken ct)
    {
        var usuario = SessaoDe(http).Usuario.Usuario;
        var encerradas = sessoes.EncerrarTodas(usuario);
        await registro.RegistrarAsync(TiposDeEvento.SaidaDeTodos, usuario, $"{encerradas} sessões", ct);
        return TypedResults.NoContent();
    }

    private static async Task<Results<NoContent, ValidationProblem, ProblemHttpResult>> Reautenticar(
        ReautenticarRequest pedido, AcessoPainel acesso, SessoesDoPainel sessoes, RegistroDeSeguranca registro,
        HttpContext http, CancellationToken ct)
    {
        var sessao = SessaoDe(http);
        var usuario = sessao.Usuario.Usuario;
        var conferencia = acesso.Conferir(usuario, pedido.Senha!);
        switch (conferencia.Resultado)
        {
            // 400, não 401: a sessão continua valendo, só a confirmação falhou
            case ResultadoDaSenha.Incorreta:
                await registro.RegistrarAsync(TiposDeEvento.ReautenticacaoFalhou, usuario, "senha incorreta", ct);
                return TypedResults.ValidationProblem(new Dictionary<string, string[]> { ["senha"] = ["Senha incorreta."] });
            case ResultadoDaSenha.Bloqueada:
                await registro.RegistrarAsync(TiposDeEvento.ReautenticacaoFalhou, usuario, "senha bloqueada", ct);
                if (conferencia.BloqueouAgora)
                    await registro.RegistrarAsync(TiposDeEvento.AcessoBloqueado, usuario,
                        $"{ProtecaoLogin.MaximoDeErros} senhas erradas em 15 min", ct);
                return TypedResults.Problem(Bloqueado, statusCode: StatusCodes.Status429TooManyRequests);
        }

        sessoes.Reautenticar(sessao.Chave);
        await registro.RegistrarAsync(TiposDeEvento.Reautenticacao, usuario, MetodosDeEntrada.Senha, ct);
        return TypedResults.NoContent();
    }

    // ---- passkeys ----

    private static Results<Ok<PasskeyOpcoesResponse>, ProblemHttpResult> OpcoesDeEntrada(ServicoDePasskeys passkeys) =>
        passkeys.Disponivel
            ? TypedResults.Ok(passkeys.OpcoesDeEntrada())
            : TypedResults.Problem(SemPasskeys, statusCode: StatusCodes.Status503ServiceUnavailable);

    private static async Task<Results<Ok<LoginResponse>, ProblemHttpResult>> EntrarComPasskey(
        PasskeyRespostaRequest pedido, ServicoDePasskeys passkeys, SessoesDoPainel sessoes, CancellationToken ct)
    {
        if (!passkeys.Disponivel)
            return TypedResults.Problem(SemPasskeys, statusCode: StatusCodes.Status503ServiceUnavailable);
        // o bloqueio por senhas erradas não se aplica aqui: a passkey é justamente a saída para quem foi bloqueado
        if (await passkeys.EntrarAsync(pedido, ct) is not { } usuario)
            return TypedResults.Problem("Não foi possível entrar com esta passkey. Tente de novo ou entre com a senha.",
                statusCode: StatusCodes.Status401Unauthorized);
        return TypedResults.Ok(NovaSessao(sessoes, usuario, MetodosDeEntrada.Passkey));
    }

    private static async Task<Results<Ok<PasskeyOpcoesResponse>, ProblemHttpResult>> OpcoesDeReautenticacao(
        ServicoDePasskeys passkeys, HttpContext http, CancellationToken ct)
    {
        if (!passkeys.Disponivel)
            return TypedResults.Problem(SemPasskeys, statusCode: StatusCodes.Status503ServiceUnavailable);
        return await passkeys.OpcoesDeReautenticacaoAsync(SessaoDe(http).Usuario, ct) is { } opcoes
            ? TypedResults.Ok(opcoes)
            : TypedResults.Problem("Você ainda não tem passkey. Confirme com a senha.", statusCode: StatusCodes.Status409Conflict);
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> ReautenticarComPasskey(
        PasskeyRespostaRequest pedido, ServicoDePasskeys passkeys, SessoesDoPainel sessoes, HttpContext http, CancellationToken ct)
    {
        if (!passkeys.Disponivel)
            return TypedResults.Problem(SemPasskeys, statusCode: StatusCodes.Status503ServiceUnavailable);
        var sessao = SessaoDe(http);
        if (!await passkeys.ReautenticarAsync(sessao.Usuario, pedido, ct))
            return TypedResults.Problem("A passkey não foi confirmada. Tente de novo ou use a senha.",
                statusCode: StatusCodes.Status400BadRequest);
        sessoes.Reautenticar(sessao.Chave);
        return TypedResults.NoContent();
    }

    private static async Task<Ok<List<PasskeyResponse>>> ListarPasskeys(ServicoDePasskeys passkeys, HttpContext http, CancellationToken ct) =>
        TypedResults.Ok(await passkeys.ListarAsync(SessaoDe(http).Usuario, ct));

    private static async Task<Results<Ok<PasskeyOpcoesResponse>, ProblemHttpResult>> OpcoesDeCadastro(
        ServicoDePasskeys passkeys, HttpContext http, CancellationToken ct)
    {
        if (!passkeys.Disponivel)
            return TypedResults.Problem(SemPasskeys, statusCode: StatusCodes.Status503ServiceUnavailable);
        return await passkeys.OpcoesDeCadastroAsync(SessaoDe(http).Usuario, ct) is { } opcoes
            ? TypedResults.Ok(opcoes)
            : TypedResults.Problem("Você já tem o número máximo de passkeys. Remova uma antes.", statusCode: StatusCodes.Status409Conflict);
    }

    private static async Task<Results<Created<PasskeyResponse>, ProblemHttpResult>> CadastrarPasskey(
        PasskeyCadastrarRequest pedido, ServicoDePasskeys passkeys, HttpContext http, CancellationToken ct)
    {
        if (!passkeys.Disponivel)
            return TypedResults.Problem(SemPasskeys, statusCode: StatusCodes.Status503ServiceUnavailable);
        var (criada, erro) = await passkeys.CadastrarAsync(SessaoDe(http).Usuario, pedido, ct);
        return criada is not null
            ? TypedResults.Created($"/api/painel/passkeys/{criada.Id}", criada)
            : TypedResults.Problem(erro, statusCode: StatusCodes.Status400BadRequest);
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> RemoverPasskey(
        int id, ServicoDePasskeys passkeys, HttpContext http, CancellationToken ct) =>
        await passkeys.RemoverAsync(SessaoDe(http).Usuario, id, ct)
            ? TypedResults.NoContent()
            : TypedResults.Problem("Passkey não encontrada.", statusCode: StatusCodes.Status404NotFound);

    // ---- registro de segurança ----

    private static async Task<Results<Ok<RegistroDeSegurancaResponse>, ProblemHttpResult>> Registro(
        int? quantidade, RegistroDeSeguranca registro, HttpContext http, CancellationToken ct)
    {
        if (!SessaoDe(http).Usuario.Administrador)
            return TypedResults.Problem("Só a administração vê o registro de segurança.", statusCode: StatusCodes.Status403Forbidden);

        var verificacao = await registro.VerificarAsync(ct);
        var eventos = await registro.UltimosAsync(Math.Clamp(quantidade ?? 50, 1, 200), ct);
        return TypedResults.Ok(new RegistroDeSegurancaResponse(verificacao.Integro, verificacao.Total,
            [.. eventos.Select(e => new EventoDeSegurancaResponse(e.Sequencia, e.OcorridoEmUtc, e.Tipo, e.Usuario, e.Ip, e.Detalhe, e.Hash))]));
    }

    private static LoginResponse NovaSessao(SessoesDoPainel sessoes, UsuarioPainel usuario, string metodo)
    {
        var (token, sessao) = sessoes.Criar(usuario, metodo);
        return new LoginResponse(token, sessao.ExpiraEm.UtcDateTime, usuario.ProfissionalId, usuario.Usuario, metodo);
    }
}
