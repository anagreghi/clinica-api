using ClinicaApi.Contratos;

namespace ClinicaApi.Painel;

public static class AutenticacaoRecente
{
    /// <summary>
    /// Exige que a pessoa tenha confirmado a identidade (senha ou passkey) nos últimos 10 minutos. Use em toda ação
    /// sensível. Sem confirmação recente, responde 401 com o tipo <see cref="TiposDeProblema.Reautenticacao"/>;
    /// o site pede a senha ou a passkey, chama <c>/api/painel/reautenticar</c> e repete a ação.
    /// </summary>
    /// <remarks>Só vale dentro do grupo protegido do painel, que já conferiu a sessão.</remarks>
    public static TBuilder ExigirAutenticacaoRecente<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(async (ctx, proximo) =>
        {
            var http = ctx.HttpContext;
            if (http.Items[typeof(SessaoPainel)] is SessaoPainel sessao
                && http.RequestServices.GetRequiredService<SessoesDoPainel>().AutenticacaoRecente(sessao))
                return await proximo(ctx);
            return Problema();
        });

    public static IResult Problema() => TypedResults.Problem(
        detail: "Por segurança, confirme sua identidade com a senha ou a passkey para continuar.",
        statusCode: StatusCodes.Status401Unauthorized,
        title: "Confirmação de identidade necessária",
        type: TiposDeProblema.Reautenticacao,
        extensions: new Dictionary<string, object?> { ["codigo"] = TiposDeProblema.Reautenticacao });
}
