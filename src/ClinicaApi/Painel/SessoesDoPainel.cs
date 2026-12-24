using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace ClinicaApi.Painel;

/// <summary>Como a pessoa provou quem é.</summary>
public static class MetodosDeEntrada
{
    public const string Senha = "senha";
    public const string Passkey = "passkey";
}

/// <param name="Chave">SHA-256 do token: é só isso que o servidor guarda.</param>
/// <param name="AutenticadoEm">Última vez que a pessoa provou quem é, com senha ou passkey (entrada ou reautenticação).</param>
public sealed record SessaoPainel(
    string Chave, UsuarioPainel Usuario, DateTimeOffset CriadaEm, DateTimeOffset UltimoUsoEm, DateTimeOffset AutenticadoEm, string Metodo)
{
    public DateTimeOffset ExpiraEm => CriadaEm + SessoesDoPainel.DuracaoMaxima;
}

/// <summary>
/// Sessões do painel, só em memória. O token é aleatório (256 bits) e vai só para o navegador; aqui fica o SHA-256
/// dele, então nem quem lê a memória do servidor consegue usar uma sessão. A sessão vence com 15 minutos sem uso e,
/// em qualquer caso, 12 horas depois da entrada. Reiniciar a API encerra todas.
/// </summary>
public sealed class SessoesDoPainel(TimeProvider relogio)
{
    public static readonly TimeSpan TempoOcioso = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan DuracaoMaxima = TimeSpan.FromHours(12);

    /// <summary>Ações sensíveis exigem senha ou passkey confirmadas há no máximo este tempo.</summary>
    public static readonly TimeSpan JanelaDeReautenticacao = TimeSpan.FromMinutes(10);

    /// <summary>Sessões abertas ao mesmo tempo por usuário; a mais antiga sai quando passa disso.</summary>
    public const int MaximoPorUsuario = 10;

    private const string Prefixo = "Bearer ";
    private const int TamanhoDoToken = 43; // 32 bytes em base64url, sem "="

    private readonly ConcurrentDictionary<string, SessaoPainel> _sessoes = new(StringComparer.Ordinal);

    private DateTimeOffset Agora => relogio.GetUtcNow();

    public (string Token, SessaoPainel Sessao) Criar(UsuarioPainel usuario, string metodo)
    {
        RemoverVencidas();
        foreach (var antiga in _sessoes.Values.Where(s => s.Usuario.Usuario == usuario.Usuario)
                     .OrderByDescending(s => s.CriadaEm).Skip(MaximoPorUsuario - 1))
            _sessoes.TryRemove(antiga.Chave, out _);

        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var agora = Agora;
        var sessao = new SessaoPainel(Chave(token), usuario, agora, agora, agora, metodo);
        _sessoes[sessao.Chave] = sessao;
        return (token, sessao);
    }

    /// <summary>Confere o header Authorization e conta como uso da sessão.</summary>
    /// <returns>A sessão, ou null se o token não existir ou tiver vencido.</returns>
    public SessaoPainel? Validar(string? authorization)
    {
        if (authorization is null || !authorization.StartsWith(Prefixo, StringComparison.OrdinalIgnoreCase))
            return null;
        var token = authorization[Prefixo.Length..].Trim();
        if (token.Length != TamanhoDoToken || !_sessoes.TryGetValue(Chave(token), out var sessao))
            return null;

        var agora = Agora;
        if (Vencida(sessao, agora))
        {
            _sessoes.TryRemove(sessao.Chave, out _);
            return null;
        }
        var usada = sessao with { UltimoUsoEm = agora };
        // se a sessão foi encerrada enquanto isto rodava, ela não volta
        return _sessoes.TryUpdate(sessao.Chave, usada, sessao) ? usada : _sessoes.GetValueOrDefault(sessao.Chave);
    }

    public bool AutenticacaoRecente(SessaoPainel sessao) => Agora - sessao.AutenticadoEm <= JanelaDeReautenticacao;

    /// <summary>Marca que a pessoa acabou de provar quem é, sem criar sessão nova nem estender o prazo de 12 horas.</summary>
    public SessaoPainel? Reautenticar(string chave)
    {
        while (_sessoes.TryGetValue(chave, out var sessao))
        {
            var atualizada = sessao with { AutenticadoEm = Agora };
            if (_sessoes.TryUpdate(chave, atualizada, sessao))
                return atualizada;
        }
        return null;
    }

    public bool Encerrar(string chave) => _sessoes.TryRemove(chave, out _);

    /// <returns>Quantas sessões foram encerradas, inclusive a de quem pediu.</returns>
    public int EncerrarTodas(string usuario)
    {
        var encerradas = 0;
        foreach (var sessao in _sessoes.Values.Where(s => s.Usuario.Usuario == usuario))
            if (_sessoes.TryRemove(sessao.Chave, out _))
                encerradas++;
        return encerradas;
    }

    /// <summary>Sessões ainda válidas do usuário.</summary>
    public int Ativas(string usuario)
    {
        var agora = Agora;
        return _sessoes.Values.Count(s => s.Usuario.Usuario == usuario && !Vencida(s, agora));
    }

    private static bool Vencida(SessaoPainel s, DateTimeOffset agora) =>
        agora - s.UltimoUsoEm >= TempoOcioso || agora - s.CriadaEm >= DuracaoMaxima;

    private void RemoverVencidas()
    {
        var agora = Agora;
        foreach (var sessao in _sessoes.Values.Where(s => Vencida(s, agora)))
            _sessoes.TryRemove(sessao.Chave, out _);
    }

    private static string Chave(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
