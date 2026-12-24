using System.Security.Cryptography;
using ClinicaApi.Contratos;
using ClinicaApi.Seguranca;

namespace ClinicaApi.Painel;

/// <summary>Quem entrou no painel. Sem profissional é a administração, que vê a agenda de todos.</summary>
public sealed record UsuarioPainel(string Usuario, string? ProfissionalId)
{
    public bool Administrador => ProfissionalId is null;
}

public enum ResultadoDaSenha { Ok, Incorreta, Bloqueada }

/// <param name="Usuario">Preenchido sempre que o usuário existe, mesmo com a senha errada (só para o registro).</param>
/// <param name="BloqueouAgora">Esta tentativa foi a que bloqueou o usuário.</param>
public sealed record ConferenciaDeSenha(ResultadoDaSenha Resultado, UsuarioPainel? Usuario, bool BloqueouAgora = false);

/// <summary>
/// Senhas da equipe. A administração usa Painel:Senha e cada profissional usa Painel:Senhas:{id}, vindas de variável
/// de ambiente. Na subida, cada senha é conferida (tamanho e vazamentos) e fica na memória só como hash Argon2id.
/// Quem não tem senha configurada não entra; quem tem senha curta, longa demais ou vazada não entra com senha, mas
/// continua existindo para entrar com uma passkey já cadastrada.
/// </summary>
public sealed class AcessoPainel(IConfiguration configuracao, TentativasDeSenha tentativas, ILogger<AcessoPainel> log)
{
    public const string Administracao = "adm";

    // conferido quando o usuário não existe ou está sem senha ativa, para que a resposta demore o mesmo tempo
    private static readonly Lazy<string> HashDeDespiste = new(() => HashDeSenha.Gerar(RandomNumberGenerator.GetHexString(32)));

    private IReadOnlyDictionary<string, string?> _senhas = new Dictionary<string, string?>();

    /// <summary>Lê as senhas configuradas e desativa as fora do padrão. Chamado uma vez, antes de a API atender.</summary>
    public async Task PrepararAsync(IVerificadorDeSenhaVazada vazadas, CancellationToken ct = default)
    {
        var configuradas = new Dictionary<string, string>(StringComparer.Ordinal);
        if (Senha("Painel:Senha") is { } senhaAdm)
            configuradas[Administracao] = senhaAdm;
        foreach (var item in configuracao.GetSection("Painel:Senhas").GetChildren())
        {
            var usuario = item.Key.Trim().ToLowerInvariant();
            if (usuario == Administracao)
                log.LogWarning("Painel:Senhas:adm foi ignorada: a senha da administração é Painel:Senha.");
            else if (Senha(item.Path) is { } senha)
                configuradas[usuario] = senha;
        }

        // as conferências no Have I Been Pwned correm juntas: a subida espera no máximo uma delas (3 s)
        var conferidas = await Task.WhenAll(configuradas.Select(async par => (par.Key, Hash: await ConferirAsync(par.Key, par.Value))));
        _senhas = conferidas.ToDictionary(c => c.Key, c => c.Hash, StringComparer.Ordinal);

        async Task<string?> ConferirAsync(string usuario, string senha)
        {
            if (senha.Length is < RegrasDeSenha.Minimo or > RegrasDeSenha.Maximo)
            {
                log.LogWarning("A senha de {Usuario} precisa ter de {Minimo} a {Maximo} caracteres: a entrada com senha " +
                               "desse usuário fica desligada até a senha ser trocada.", usuario, RegrasDeSenha.Minimo, RegrasDeSenha.Maximo);
                return null;
            }
            if (await vazadas.EstaVazadaAsync(senha, ct))
            {
                log.LogWarning("A senha de {Usuario} aparece em vazamentos conhecidos (Have I Been Pwned): a entrada com senha " +
                               "desse usuário fica desligada até a senha ser trocada.", usuario);
                return null;
            }
            return HashDeSenha.Gerar(senha);
        }
    }

    /// <summary>Normaliza o que foi digitado: "Marina " e "marina" são o mesmo usuário.</summary>
    public static UsuarioPainel? Identificar(string? usuario)
    {
        if (string.IsNullOrWhiteSpace(usuario))
            return null;
        var id = usuario.Trim().ToLowerInvariant();
        return new UsuarioPainel(id, id == Administracao ? null : id);
    }

    /// <summary>O usuário tem senha configurada (ativa ou desligada). Sem isso, nem a passkey entra.</summary>
    public UsuarioPainel? Buscar(string usuario) =>
        Identificar(usuario) is { } quem && _senhas.ContainsKey(quem.Usuario) ? quem : null;

    /// <summary>
    /// Confere a senha. Depois de <see cref="TentativasDeSenha.FalhasParaBloquear"/> erros em 15 minutos, a entrada com
    /// senha do usuário fica bloqueada; usuário inexistente recebe exatamente as mesmas respostas.
    /// </summary>
    public ConferenciaDeSenha Conferir(string? usuario, string senha)
    {
        var chave = Identificar(usuario)?.Usuario ?? "";
        var existente = Buscar(chave);
        if (tentativas.EstaBloqueado(chave))
            return new(ResultadoDaSenha.Bloqueada, existente);

        var hash = existente is null ? null : _senhas[chave];
        var confere = HashDeSenha.Confere(senha, hash ?? HashDeDespiste.Value) && hash is not null;
        if (!confere)
        {
            var bloqueou = tentativas.RegistrarFalha(chave);
            return new(bloqueou ? ResultadoDaSenha.Bloqueada : ResultadoDaSenha.Incorreta, existente, bloqueou);
        }

        tentativas.Limpar(chave);
        return new(ResultadoDaSenha.Ok, existente);
    }

    private string? Senha(string chave) => configuracao[chave] is { Length: > 0 } senha && !string.IsNullOrWhiteSpace(senha) ? senha : null;
}
