using ClinicaApi.Agenda;
using Microsoft.Extensions.Options;

namespace ClinicaApi.Protecao;

/// <summary>Limita quantas sessões o mesmo visitante marca em 24 horas. Só conta a reserva que deu certo.</summary>
public sealed class LimiteDeReservas(TimeProvider relogio, IOptions<AgendaOptions> opcoes)
{
    private readonly JanelaDeUso _reservas = new(relogio, opcoes.Value.AgendamentosPorDia, TimeSpan.FromDays(1));

    public DateTimeOffset? Registrar(string visitante) => _reservas.Registrar(visitante);
    public void Devolver(string visitante, DateTimeOffset uso) => _reservas.Devolver(visitante, uso);
}
