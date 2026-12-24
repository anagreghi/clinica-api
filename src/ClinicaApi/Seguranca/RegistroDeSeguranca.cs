using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ClinicaApi.Dados;
using ClinicaApi.Dominio;
using ClinicaApi.Protecao;
using Microsoft.EntityFrameworkCore;

namespace ClinicaApi.Seguranca;

/// <summary>Nomes dos eventos gravados no registro de segurança.</summary>
public static class TiposDeEvento
{
    public const string EntradaOk = "entrada-ok";
    public const string EntradaFalhou = "entrada-falhou";
    public const string AcessoBloqueado = "acesso-bloqueado";
    public const string Saida = "saida";
    public const string SaidaDeTodos = "saida-de-todos";
    public const string Reautenticacao = "reautenticacao";
    public const string ReautenticacaoFalhou = "reautenticacao-falhou";
    public const string PasskeyCadastrada = "passkey-cadastrada";
    public const string PasskeyRemovida = "passkey-removida";
    public const string PasskeyUsada = "passkey-usada";
    public const string CancelamentoPelaClinica = "cancelamento-pela-clinica";
    public const string BloqueioDeAgendaCriado = "bloqueio-de-agenda-criado";
    public const string BloqueioDeAgendaRemovido = "bloqueio-de-agenda-removido";
}

/// <param name="Integro">A corrente está completa e nenhum registro foi alterado.</param>
/// <param name="PrimeiraFalha">Sequência do primeiro registro que não confere, se houver.</param>
public sealed record ResultadoDaVerificacao(bool Integro, long Total, long? PrimeiraFalha);

/// <summary>Um registro por vez para a API inteira: dois ao mesmo tempo pegariam o mesmo "anterior".</summary>
public sealed class TravaDoRegistro
{
    public SemaphoreSlim Fila { get; } = new(1, 1);
}

/// <summary>
/// Registro de eventos de segurança, só-inclusão e encadeado por hash: cada registro guarda o SHA-256 do anterior
/// mais o próprio conteúdo. No banco, gatilhos recusam UPDATE e DELETE nesta tabela.
/// </summary>
public sealed class RegistroDeSeguranca(
    ClinicaDbContext db, TimeProvider relogio, IHttpContextAccessor contexto, Visitante visitante, TravaDoRegistro trava)
{
    public const string HashInicial = "0000000000000000000000000000000000000000000000000000000000000000";

    /// <summary>Grava o evento na hora, num salvamento próprio. Chame depois de salvar a mudança que ele descreve.</summary>
    /// <param name="detalhe">Nunca senha, token, nem nome, telefone ou e-mail de paciente.</param>
    public async Task RegistrarAsync(string tipo, string? usuario, string? detalhe = null, CancellationToken ct = default)
    {
        var ip = contexto.HttpContext is { } http ? visitante.Ip(http)?.ToString() : null;
        await trava.Fila.WaitAsync(ct);
        try
        {
            var ultimo = await db.EventosDeSeguranca.AsNoTracking().OrderByDescending(e => e.Sequencia)
                .Select(e => new { e.Sequencia, e.Hash }).FirstOrDefaultAsync(ct);
            var evento = new EventoDeSeguranca
            {
                Sequencia = (ultimo?.Sequencia ?? 0) + 1,
                OcorridoEmUtc = relogio.GetUtcNow().UtcDateTime,
                Tipo = tipo,
                Usuario = Cortar(usuario, 30),
                Ip = Cortar(ip, 45),
                Detalhe = Cortar(detalhe, 100),
                HashAnterior = ultimo?.Hash ?? HashInicial,
                Hash = "",
            };
            evento.Hash = CalcularHash(evento);
            db.EventosDeSeguranca.Add(evento);
            await db.SaveChangesAsync(ct);
            db.Entry(evento).State = EntityState.Detached;
        }
        finally
        {
            trava.Fila.Release();
        }
    }

    /// <summary>Os eventos mais recentes, do último para o primeiro.</summary>
    public Task<List<EventoDeSeguranca>> UltimosAsync(int quantidade, CancellationToken ct) =>
        db.EventosDeSeguranca.AsNoTracking().OrderByDescending(e => e.Sequencia).Take(quantidade).ToListAsync(ct);

    /// <summary>Percorre a corrente inteira e recalcula cada hash.</summary>
    public async Task<ResultadoDaVerificacao> VerificarAsync(CancellationToken ct = default)
    {
        var (anterior, esperada, total) = (HashInicial, 1L, 0L);
        await foreach (var evento in db.EventosDeSeguranca.AsNoTracking().OrderBy(e => e.Sequencia).AsAsyncEnumerable().WithCancellation(ct))
        {
            total++;
            if (evento.Sequencia != esperada || evento.HashAnterior != anterior || evento.Hash != CalcularHash(evento))
                return new(false, total, esperada);
            (anterior, esperada) = (evento.Hash, esperada + 1);
        }
        return new(true, total, null);
    }

    /// <summary>SHA-256 do hash anterior mais o conteúdo em forma canônica (array JSON, data em ISO 8601 UTC).</summary>
    public static string CalcularHash(EventoDeSeguranca e)
    {
        var data = DateTime.SpecifyKind(e.OcorridoEmUtc, DateTimeKind.Utc)
            .ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture);
        var conteudo = JsonSerializer.Serialize(new object?[] { e.Sequencia, data, e.Tipo, e.Usuario, e.Ip, e.Detalhe });
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(e.HashAnterior + "\n" + conteudo)));
    }

    private static string? Cortar(string? texto, int maximo) => texto?.Length > maximo ? texto[..maximo] : texto;
}
