using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using ClinicaApi.Contratos;
using ClinicaApi.Dados;
using ClinicaApi.Dominio;
using ClinicaApi.Seguranca;
using Fido2NetLib;
using Fido2NetLib.Objects;
using Microsoft.EntityFrameworkCore;

namespace ClinicaApi.Painel;

/// <summary>Configuração das passkeys (seção <c>Passkeys</c>).</summary>
public sealed class OpcoesDePasskeys
{
    /// <summary>Domínio do site, sem protocolo nem porta (o "RP ID" do WebAuthn). Vazio desliga as passkeys.</summary>
    public string? RpId { get; set; }

    /// <summary>Endereços completos de onde o site é aberto, como <c>https://anagreghi.github.io</c>.</summary>
    public string[] Origens { get; set; } = [];

    /// <summary>Nome que o aparelho mostra ao criar a passkey.</summary>
    public string NomeRp { get; set; } = "Acolher · Painel da clínica";
}

/// <summary>A biblioteca FIDO2 já configurada, ou null quando as passkeys não foram configuradas.</summary>
public sealed class ProvedorFido2
{
    public ProvedorFido2(OpcoesDePasskeys opcoes, bool desenvolvimento)
    {
        if (string.IsNullOrWhiteSpace(opcoes.RpId))
            return;
        var rpId = opcoes.RpId.Trim().ToLowerInvariant();
        if (opcoes.Origens.Length == 0)
            throw new InvalidOperationException($"Passkeys:Origens precisa listar os endereços do site (ex.: https://{rpId}).");
        foreach (var origem in opcoes.Origens)
        {
            // a origem tem de ser HTTPS (ou localhost em desenvolvimento) e pertencer ao domínio do RP ID
            if (!Uri.TryCreate(origem, UriKind.Absolute, out var uri) || uri.AbsolutePath != "/" || origem.EndsWith('/')
                || !(uri.Scheme == Uri.UriSchemeHttps || (desenvolvimento && uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback))
                || !(uri.Host == rpId || uri.Host.EndsWith("." + rpId, StringComparison.Ordinal)))
                throw new InvalidOperationException($"Passkeys:Origens tem um endereço inválido para o RP ID {rpId}: {origem}");
        }

        RpId = rpId;
        Fido = new Fido2(new Fido2Configuration
        {
            RPID = rpId,
            RPName = opcoes.NomeRp,
            Origins = opcoes.Origens.ToHashSet(StringComparer.Ordinal),
            Timeout = (uint)DesafiosDePasskey.Validade.TotalMilliseconds,
        });
    }

    public IFido2? Fido { get; }
    public string? RpId { get; }
}

/// <summary>
/// Desafios do WebAuthn guardados no servidor: valem 5 minutos, uma vez só, e só para a finalidade (e o usuário)
/// de quando foram criados.
/// </summary>
public sealed class DesafiosDePasskey(TimeProvider relogio)
{
    public static readonly TimeSpan Validade = TimeSpan.FromMinutes(5);
    private const int Limite = 10_000;

    public sealed record Desafio(string Finalidade, string? Usuario, string Opcoes, DateTimeOffset VenceEm);

    private readonly ConcurrentDictionary<string, Desafio> _desafios = new(StringComparer.Ordinal);

    public string Guardar(string finalidade, string? usuario, string opcoes)
    {
        var agora = relogio.GetUtcNow();
        if (_desafios.Count >= Limite)
        {
            foreach (var (id, d) in _desafios)
                if (d.VenceEm <= agora)
                    _desafios.TryRemove(id, out _);
            // ainda cheio: sai o que vence primeiro
            while (_desafios.Count >= Limite && _desafios.MinBy(p => p.Value.VenceEm) is { Key: { } maisVelho })
                _desafios.TryRemove(maisVelho, out _);
        }
        var novo = RandomNumberGenerator.GetHexString(32, lowercase: true);
        _desafios[novo] = new Desafio(finalidade, usuario, opcoes, agora + Validade);
        return novo;
    }

    /// <summary>Tira o desafio da lista: mesmo se não servir, ele não vale uma segunda vez.</summary>
    public Desafio? Retirar(string id, string finalidade, string? usuario) =>
        _desafios.TryRemove(id, out var desafio)
        && desafio.Finalidade == finalidade && desafio.Usuario == usuario && desafio.VenceEm > relogio.GetUtcNow()
            ? desafio
            : null;
}

/// <summary>
/// Cadastro e uso de passkeys (WebAuthn/FIDO2) com credencial descobrível e verificação do usuário obrigatória
/// (biometria, PIN ou senha do aparelho).
/// </summary>
public sealed class ServicoDePasskeys(
    ClinicaDbContext db,
    ProvedorFido2 provedor,
    DesafiosDePasskey desafios,
    AcessoPainel acesso,
    TimeProvider relogio,
    RegistroDeSeguranca registro,
    ILogger<ServicoDePasskeys> log)
{
    private const string Cadastro = "cadastro", Entrada = "entrada", Reautenticacao = "reautenticacao";

    public bool Disponivel => provedor.Fido is not null;

    private IFido2 Fido => provedor.Fido ?? throw new InvalidOperationException("Passkeys não configuradas.");
    private DateTime Agora => relogio.GetUtcNow().UtcDateTime;

    public async Task<List<PasskeyResponse>> ListarAsync(UsuarioPainel usuario, CancellationToken ct) =>
        await db.Passkeys.AsNoTracking().Where(p => p.Usuario == usuario.Usuario).OrderBy(p => p.CriadaEmUtc)
            .Select(p => new PasskeyResponse(p.Id, p.Nome, p.CriadaEmUtc, p.UsadaEmUtc, p.Sincronizada))
            .ToListAsync(ct);

    /// <returns>Null se já houver o máximo de passkeys.</returns>
    public async Task<PasskeyOpcoesResponse?> OpcoesDeCadastroAsync(UsuarioPainel usuario, CancellationToken ct)
    {
        var existentes = await db.Passkeys.AsNoTracking().Where(p => p.Usuario == usuario.Usuario).ToListAsync(ct);
        if (existentes.Count >= RegrasDePasskey.MaximoPorUsuario)
            return null;

        var opcoes = Fido.RequestNewCredential(new RequestNewCredentialParams
        {
            // o mesmo identificador aleatório para todas as passkeys da pessoa
            User = new Fido2User
            {
                Id = existentes.FirstOrDefault()?.IdDoUsuarioWebAuthn ?? RandomNumberGenerator.GetBytes(32),
                Name = usuario.Usuario,
                DisplayName = usuario.Usuario,
            },
            // o mesmo autenticador não é cadastrado duas vezes
            ExcludeCredentials = existentes.Select(Descritor).ToList(),
            AuthenticatorSelection = new AuthenticatorSelection
            {
                // credencial "descobrível": permite entrar sem digitar o usuário
                ResidentKey = ResidentKeyRequirement.Required,
                UserVerification = UserVerificationRequirement.Required,
            },
            AttestationPreference = AttestationConveyancePreference.None,
        });
        var json = opcoes.ToJson();
        return new PasskeyOpcoesResponse(desafios.Guardar(Cadastro, usuario.Usuario, json), json);
    }

    /// <returns>A passkey criada, ou o motivo da recusa.</returns>
    public async Task<(PasskeyResponse? Passkey, string? Erro)> CadastrarAsync(
        UsuarioPainel usuario, PasskeyCadastrarRequest pedido, CancellationToken ct)
    {
        if (desafios.Retirar(pedido.Id!, Cadastro, usuario.Usuario) is not { } desafio)
            return (null, "O pedido de cadastro venceu. Tente de novo.");
        try
        {
            var resposta = JsonSerializer.Deserialize<AuthenticatorAttestationRawResponse>(pedido.Resposta!)
                ?? throw new JsonException("Resposta vazia.");
            var originais = CredentialCreateOptions.FromJson(desafio.Opcoes);
            var credencial = await Fido.MakeNewCredentialAsync(new MakeNewCredentialParams
            {
                AttestationResponse = resposta,
                OriginalOptions = originais,
                IsCredentialIdUniqueToUserCallback = async (p, c) => !await db.Passkeys.AnyAsync(x => x.IdDaCredencial == p.CredentialId, c),
            }, ct);

            if (await db.Passkeys.CountAsync(p => p.Usuario == usuario.Usuario, ct) >= RegrasDePasskey.MaximoPorUsuario)
                return (null, "Você já tem o número máximo de passkeys. Remova uma antes.");
            var passkey = new Passkey
            {
                Usuario = usuario.Usuario,
                Nome = pedido.Nome!.Trim(),
                IdDaCredencial = credencial.Id,
                IdDoUsuarioWebAuthn = originais.User.Id,
                ChavePublica = credencial.PublicKey,
                Contador = credencial.SignCount,
                Transportes = credencial.Transports is { Length: > 0 } t ? string.Join(',', t.Select(Nome)) : null,
                Sincronizada = credencial.IsBackedUp,
                CriadaEmUtc = Agora,
            };
            db.Passkeys.Add(passkey);
            await db.SaveChangesAsync(ct);
            await registro.RegistrarAsync(TiposDeEvento.PasskeyCadastrada, usuario.Usuario, $"passkey #{passkey.Id}", ct);
            return (new PasskeyResponse(passkey.Id, passkey.Nome, passkey.CriadaEmUtc, null, passkey.Sincronizada), null);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogWarning("Cadastro de passkey recusado: {Motivo}", e.Message);
            return (null, "Não foi possível cadastrar a passkey. Tente de novo.");
        }
    }

    /// <returns>Falso se não existir ou não for desta pessoa.</returns>
    public async Task<bool> RemoverAsync(UsuarioPainel usuario, int id, CancellationToken ct)
    {
        // a conferência do dono fica na própria consulta: sem acesso à passkey de outra pessoa
        var removidas = await db.Passkeys.Where(p => p.Id == id && p.Usuario == usuario.Usuario).ExecuteDeleteAsync(ct);
        if (removidas == 0)
            return false;
        await registro.RegistrarAsync(TiposDeEvento.PasskeyRemovida, usuario.Usuario, $"passkey #{id}", ct);
        return true;
    }

    /// <summary>Desafio para entrar sem digitar o usuário: o navegador oferece as passkeys deste site.</summary>
    public PasskeyOpcoesResponse OpcoesDeEntrada()
    {
        var opcoes = Fido.GetAssertionOptions(new GetAssertionOptionsParams
        {
            AllowedCredentials = [],
            UserVerification = UserVerificationRequirement.Required,
        });
        var json = opcoes.ToJson();
        return new PasskeyOpcoesResponse(desafios.Guardar(Entrada, null, json), json);
    }

    /// <returns>O dono da passkey, ou null se a resposta não conferir.</returns>
    public async Task<UsuarioPainel?> EntrarAsync(PasskeyRespostaRequest pedido, CancellationToken ct)
    {
        if (desafios.Retirar(pedido.Id!, Entrada, null) is not { } desafio)
        {
            await registro.RegistrarAsync(TiposDeEvento.EntradaFalhou, null, "passkey: desafio vencido ou já usado", ct);
            return null;
        }
        if (await VerificarAsync(desafio, pedido.Resposta!, null, TiposDeEvento.EntradaFalhou, ct) is not var (passkey, dono))
            return null;
        await registro.RegistrarAsync(TiposDeEvento.EntradaOk, dono.Usuario, $"passkey #{passkey.Id}", ct);
        return dono;
    }

    /// <returns>Null se a pessoa não tiver passkey.</returns>
    public async Task<PasskeyOpcoesResponse?> OpcoesDeReautenticacaoAsync(UsuarioPainel usuario, CancellationToken ct)
    {
        var minhas = await db.Passkeys.AsNoTracking().Where(p => p.Usuario == usuario.Usuario).ToListAsync(ct);
        if (minhas.Count == 0)
            return null;
        var opcoes = Fido.GetAssertionOptions(new GetAssertionOptionsParams
        {
            AllowedCredentials = minhas.Select(Descritor).ToList(),
            UserVerification = UserVerificationRequirement.Required,
        });
        var json = opcoes.ToJson();
        return new PasskeyOpcoesResponse(desafios.Guardar(Reautenticacao, usuario.Usuario, json), json);
    }

    public async Task<bool> ReautenticarAsync(UsuarioPainel usuario, PasskeyRespostaRequest pedido, CancellationToken ct)
    {
        if (desafios.Retirar(pedido.Id!, Reautenticacao, usuario.Usuario) is not { } desafio)
        {
            await registro.RegistrarAsync(TiposDeEvento.ReautenticacaoFalhou, usuario.Usuario, "passkey: desafio vencido ou já usado", ct);
            return false;
        }
        if (await VerificarAsync(desafio, pedido.Resposta!, usuario.Usuario, TiposDeEvento.ReautenticacaoFalhou, ct) is not var (passkey, _))
            return false;
        await registro.RegistrarAsync(TiposDeEvento.Reautenticacao, usuario.Usuario, $"passkey #{passkey.Id}", ct);
        return true;
    }

    private async Task<(Passkey Passkey, UsuarioPainel Dono)?> VerificarAsync(
        DesafiosDePasskey.Desafio desafio, string respostaJson, string? usuarioEsperado, string eventoDeFalha, CancellationToken ct)
    {
        Passkey? passkey = null;
        try
        {
            var resposta = JsonSerializer.Deserialize<AuthenticatorAssertionRawResponse>(respostaJson)
                ?? throw new JsonException("Resposta vazia.");
            passkey = await db.Passkeys.SingleOrDefaultAsync(p => p.IdDaCredencial == resposta.RawId, ct);
            if (passkey is null || (usuarioEsperado is not null && passkey.Usuario != usuarioEsperado))
                throw new InvalidOperationException("Passkey desconhecida ou de outra pessoa.");
            // sem senha configurada o usuário deixou de existir: a passkey dele também para de valer
            var dono = acesso.Buscar(passkey.Usuario) ?? throw new InvalidOperationException("Usuário sem acesso ao painel.");

            var donaDaCredencial = passkey;
            var resultado = await Fido.MakeAssertionAsync(new MakeAssertionParams
            {
                AssertionResponse = resposta,
                OriginalOptions = AssertionOptions.FromJson(desafio.Opcoes),
                StoredPublicKey = passkey.ChavePublica,
                StoredSignatureCounter = passkey.Contador,
                IsUserHandleOwnerOfCredentialIdCallback = (p, _) => Task.FromResult(
                    p.UserHandle.AsSpan().SequenceEqual(donaDaCredencial.IdDoUsuarioWebAuthn)
                    && p.CredentialId.AsSpan().SequenceEqual(donaDaCredencial.IdDaCredencial)),
            }, ct);

            passkey.Contador = resultado.SignCount;
            passkey.Sincronizada = resultado.IsBackedUp;
            passkey.UsadaEmUtc = Agora;
            await db.SaveChangesAsync(ct);
            await registro.RegistrarAsync(TiposDeEvento.PasskeyUsada, dono.Usuario, $"passkey #{passkey.Id}", ct);
            return (passkey, dono);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            log.LogWarning("Passkey recusada: {Motivo}", e.Message);
            await registro.RegistrarAsync(eventoDeFalha, passkey?.Usuario,
                passkey is null ? "passkey desconhecida" : $"passkey #{passkey.Id} recusada", ct);
            return null;
        }
    }

    private static PublicKeyCredentialDescriptor Descritor(Passkey p) => new(
        PublicKeyCredentialType.PublicKey, p.IdDaCredencial,
        p.Transportes?.Split(',')
            .Select(t => Enum.TryParse<AuthenticatorTransport>(t.Replace("-", ""), true, out var v) ? v : (AuthenticatorTransport?)null)
            .OfType<AuthenticatorTransport>().ToArray());

    private static string Nome(AuthenticatorTransport t) => JsonSerializer.Serialize(t).Trim('"');
}
