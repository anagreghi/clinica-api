namespace ClinicaApi.Protecao;

/// <summary>
/// Limita as senhas erradas por usuário, somando todos os endereços de onde vêm.
/// Quem já entrou da mesma rede não é barrado, para que ninguém consiga trancar a equipe do lado de fora.
/// </summary>
public sealed class ProtecaoLogin(TimeProvider relogio)
{
    public const int MaximoDeErros = 10;
    public static readonly TimeSpan Janela = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan ValidadeDaRede = TimeSpan.FromDays(30);

    private readonly JanelaDeUso _erros = new(relogio, MaximoDeErros, Janela);
    private readonly Lock _trava = new();
    private readonly Dictionary<(string Usuario, string Visitante), DateTimeOffset> _conhecidos = [];

    /// <returns>O resultado de <paramref name="entrar"/>, ou Bloqueado se a tentativa nem foi avaliada.</returns>
    public (bool Bloqueado, T? Resultado) Tentar<T>(string? usuario, string visitante, Func<T?> entrar) where T : struct
    {
        var nome = usuario?.Trim().ToLowerInvariant() ?? "";
        // conta antes de conferir a senha: tentativas simultâneas não passam do limite
        var uso = _erros.Registrar(nome);
        if (uso is null && !Conhecido(nome, visitante))
            return (true, null);

        var resultado = entrar();
        if (resultado is not null)
        {
            if (uso is { } registrado)
                _erros.Devolver(nome, registrado);
            lock (_trava)
                _conhecidos[(nome, visitante)] = relogio.GetUtcNow();
        }
        return (false, resultado);
    }

    private bool Conhecido(string usuario, string visitante)
    {
        lock (_trava)
            return _conhecidos.TryGetValue((usuario, visitante), out var entrou)
                && relogio.GetUtcNow() - entrou < ValidadeDaRede;
    }
}
