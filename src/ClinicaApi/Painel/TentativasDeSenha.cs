using System.Collections.Concurrent;

namespace ClinicaApi.Painel;

/// <summary>
/// Senhas erradas por usuário, só em memória. Usuários que não existem são contados do mesmo jeito, para que a
/// resposta não revele quem existe. Isto se soma ao limite por IP.
/// </summary>
public sealed class TentativasDeSenha(TimeProvider relogio)
{
    public const int FalhasParaBloquear = 10;
    public static readonly TimeSpan Janela = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan TempoDeBloqueio = TimeSpan.FromMinutes(15);

    private const int Limite = 10_000; // o limite por IP já segura; isto só impede crescer sem fim

    private sealed class Conta
    {
        public readonly Queue<DateTimeOffset> Falhas = new();
        public DateTimeOffset? BloqueadaAte;
    }

    private readonly ConcurrentDictionary<string, Conta> _contas = new(StringComparer.Ordinal);

    private DateTimeOffset Agora => relogio.GetUtcNow();

    public bool EstaBloqueado(string usuario)
    {
        if (!_contas.TryGetValue(usuario, out var conta))
            return false;
        lock (conta)
            return conta.BloqueadaAte > Agora;
    }

    /// <returns>Verdadeiro se esta falha bloqueou o usuário.</returns>
    public bool RegistrarFalha(string usuario)
    {
        if (_contas.Count >= Limite)
            Limpar();
        var conta = _contas.GetOrAdd(usuario, _ => new Conta());
        var agora = Agora;
        lock (conta)
        {
            // só contam os erros dos últimos 15 minutos
            while (conta.Falhas.TryPeek(out var antiga) && agora - antiga >= Janela)
                conta.Falhas.Dequeue();
            conta.Falhas.Enqueue(agora);
            if (conta.Falhas.Count < FalhasParaBloquear)
                return false;
            conta.Falhas.Clear();
            conta.BloqueadaAte = agora + TempoDeBloqueio;
            return true;
        }
    }

    /// <summary>Senha certa: a contagem recomeça.</summary>
    public void Limpar(string usuario) => _contas.TryRemove(usuario, out _);

    private void Limpar()
    {
        var agora = Agora;
        foreach (var (usuario, conta) in _contas)
        {
            lock (conta)
            {
                var bloqueada = conta.BloqueadaAte > agora;
                var falhaRecente = conta.Falhas.Count > 0 && agora - conta.Falhas.Last() < Janela;
                if (!bloqueada && !falhaRecente)
                    _contas.TryRemove(usuario, out _);
            }
        }
    }
}
