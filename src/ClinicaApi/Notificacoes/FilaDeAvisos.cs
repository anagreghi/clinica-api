using System.Threading.Channels;
using ClinicaApi.Dominio;

namespace ClinicaApi.Notificacoes;

/// <summary>
/// O que vai no e-mail. Sem nome, contato ou mensagem do paciente: são dados de saúde e ficam só no painel.
/// </summary>
public sealed record AvisoDeAgendamento(
    string Protocolo, string ProfissionalId, string Profissional, string Servico, DateTime Inicio, Modalidade Modalidade);

/// <summary>Fila em memória: o paciente não espera o e-mail sair para receber a confirmação.</summary>
public sealed class FilaDeAvisos
{
    private readonly Channel<AvisoDeAgendamento> _canal = Channel.CreateBounded<AvisoDeAgendamento>(200);

    public ChannelReader<AvisoDeAgendamento> Leitor => _canal.Reader;

    /// <summary>Devolve false se a fila estiver cheia; o agendamento continua valendo.</summary>
    public bool Enfileirar(Agendamento a) => _canal.Writer.TryWrite(new AvisoDeAgendamento(
        a.Protocolo, a.ProfissionalId, a.Profissional!.Nome, a.Servico!.Nome, a.Inicio, a.Modalidade));
}
