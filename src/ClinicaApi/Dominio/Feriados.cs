namespace ClinicaApi.Dominio;

/// <summary>Feriados nacionais (fixos e móveis) em que a clínica não abre.</summary>
public static class Feriados
{
    private static readonly Dictionary<(int Mes, int Dia), string> Fixos = new()
    {
        [(1, 1)] = "Confraternização Universal",
        [(4, 21)] = "Tiradentes",
        [(5, 1)] = "Dia do Trabalho",
        [(9, 7)] = "Independência do Brasil",
        [(10, 12)] = "Nossa Senhora Aparecida",
        [(11, 2)] = "Finados",
        [(11, 15)] = "Proclamação da República",
        [(11, 20)] = "Dia da Consciência Negra",
        [(12, 25)] = "Natal",
    };

    public static bool EhFeriado(DateOnly data) => Nome(data) is not null;

    public static string? Nome(DateOnly data)
    {
        if (Fixos.TryGetValue((data.Month, data.Day), out var nome))
            return nome;

        return (data.DayNumber - Pascoa(data.Year).DayNumber) switch
        {
            -48 or -47 => "Carnaval",
            -2 => "Sexta-feira Santa",
            60 => "Corpus Christi",
            _ => null,
        };
    }

    /// <summary>Domingo de Páscoa pelo algoritmo de Meeus/Jones/Butcher (calendário gregoriano).</summary>
    public static DateOnly Pascoa(int ano)
    {
        int a = ano % 19, b = ano / 100, c = ano % 100;
        int d = b / 4, e = b % 4, f = (b + 8) / 25, g = (b - f + 1) / 3;
        int h = (19 * a + b - d - g + 15) % 30;
        int i = c / 4, k = c % 4;
        int l = (32 + 2 * e + 2 * i - h - k) % 7;
        int m = (a + 11 * h + 22 * l) / 451;
        int mes = (h + l - 7 * m + 114) / 31;
        int dia = (h + l - 7 * m + 114) % 31 + 1;
        return new DateOnly(ano, mes, dia);
    }
}
