namespace ClinicaApi.Protecao;

public enum ResultadoDaSenha { Ok, Incorreta, Bloqueada }

/// <summary>
/// Limita as senhas erradas por usuário, somando todos os endereços de onde vêm (o limite por IP fica no rate limiter).
/// <see cref="MaximoDeErros"/> erros em <see cref="Janela"/> bloqueiam a entrada com senha desse usuário por
/// <see cref="TempoDeBloqueio"/>; a passkey continua entrando, e é ela a saída para quem foi trancado do lado de fora.
/// Usuários que não existem são contados do mesmo jeito, para que a resposta não revele quem existe.
/// Fica na memória: reiniciar a API zera a contagem.
/// </summary>
public sealed class ProtecaoLogin(TimeProvider relogio)
{
    public const int MaximoDeErros = 10;
    public static readonly TimeSpan Janela = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan TempoDeBloqueio = TimeSpan.FromMinutes(15);

    private readonly JanelaDeUso _erros = new(relogio, MaximoDeErros, Janela);
    private readonly Lock _trava = new();
    private readonly Dictionary<string, DateTimeOffset> _bloqueados = [];
    private DateTimeOffset _proximaLimpeza;

    /// <param name="usuario">Já normalizado (sem espaços nas pontas, minúsculo).</param>
    /// <param name="senhaConfere">Só é chamada se o usuário não estiver bloqueado.</param>
    /// <returns>O resultado e se foi esta tentativa que bloqueou o usuário.</returns>
    public (ResultadoDaSenha Resultado, bool BloqueouAgora) Tentar(string usuario, Func<bool> senhaConfere)
    {
        if (Bloqueado(usuario))
            return (ResultadoDaSenha.Bloqueada, false);

        // conta antes de conferir a senha: tentativas simultâneas não passam do limite
        if (_erros.Registrar(usuario) is not { } uso)
            return (ResultadoDaSenha.Bloqueada, false);

        if (senhaConfere())
        {
            // devolve só a própria tentativa: a senha certa não apaga os erros anteriores
            _erros.Devolver(usuario, uso);
            return (ResultadoDaSenha.Ok, false);
        }

        if (!_erros.Esgotada(usuario))
            return (ResultadoDaSenha.Incorreta, false);

        lock (_trava)
        {
            if (BloqueadoSemTrava(usuario, relogio.GetUtcNow()))
                return (ResultadoDaSenha.Bloqueada, false);
            _bloqueados[usuario] = relogio.GetUtcNow() + TempoDeBloqueio;
            return (ResultadoDaSenha.Bloqueada, true);
        }
    }

    private bool Bloqueado(string usuario)
    {
        lock (_trava)
            return BloqueadoSemTrava(usuario, relogio.GetUtcNow());
    }

    private bool BloqueadoSemTrava(string usuario, DateTimeOffset agora)
    {
        // sem isto, cada usuário inventado ocuparia memória para sempre
        if (agora >= _proximaLimpeza)
        {
            _proximaLimpeza = agora + TempoDeBloqueio;
            foreach (var (chave, ate) in _bloqueados)
                if (ate <= agora)
                    _bloqueados.Remove(chave);
        }
        return _bloqueados.TryGetValue(usuario, out var bloqueadoAte) && bloqueadoAte > agora;
    }
}
