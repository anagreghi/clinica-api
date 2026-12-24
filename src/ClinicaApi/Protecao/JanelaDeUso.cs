namespace ClinicaApi.Protecao;

/// <summary>Conta usos por chave em uma janela de tempo deslizante. Fica na memória: reiniciar a API zera a contagem.</summary>
public sealed class JanelaDeUso(TimeProvider relogio, int maximo, TimeSpan janela)
{
    private readonly Lock _trava = new();
    private readonly Dictionary<string, List<DateTimeOffset>> _usos = [];
    private DateTimeOffset _proximaLimpeza;

    /// <summary>Registra um uso agora. Devolve null se a chave já atingiu o máximo na janela.</summary>
    public DateTimeOffset? Registrar(string chave)
    {
        lock (_trava)
        {
            var agora = relogio.GetUtcNow();
            Limpar(agora);
            if (!_usos.TryGetValue(chave, out var usos))
                _usos[chave] = usos = [];
            usos.RemoveAll(u => u <= agora - janela);
            if (usos.Count >= maximo)
                return null;
            usos.Add(agora);
            return agora;
        }
    }

    /// <summary>A chave já atingiu o máximo na janela.</summary>
    public bool Esgotada(string chave)
    {
        lock (_trava)
        {
            var desde = relogio.GetUtcNow() - janela;
            return _usos.TryGetValue(chave, out var usos) && usos.Count(u => u > desde) >= maximo;
        }
    }

    /// <summary>Desfaz um registro, quando a operação não chegou a acontecer.</summary>
    public void Devolver(string chave, DateTimeOffset uso)
    {
        lock (_trava)
        {
            if (_usos.TryGetValue(chave, out var usos))
                usos.Remove(uso);
        }
    }

    // sem isto, cada chave nova ocuparia memória para sempre
    private void Limpar(DateTimeOffset agora)
    {
        if (agora < _proximaLimpeza)
            return;
        _proximaLimpeza = agora + janela;
        foreach (var (chave, usos) in _usos)
            if (usos.All(u => u <= agora - janela))
                _usos.Remove(chave);
    }
}
