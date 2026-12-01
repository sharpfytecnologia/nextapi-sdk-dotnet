using System.Globalization;
using System.Net.Http.Headers;

namespace Sharpfy.Nextapi;

/// <summary>Limites de requisição informados pela API nos cabeçalhos <c>X-RateLimit-*</c> de cada resposta.</summary>
/// <param name="Limit">Chamadas por minuto em vigor (<c>X-RateLimit-Limit</c>).</param>
/// <param name="Remaining">Quantas ainda cabem na janela de 60 s, já descontada a resposta que trouxe a informação.</param>
/// <param name="Reset">Segundos até abrir a próxima vaga; 0 enquanto ainda há vaga.</param>
/// <param name="LimitDay">Só no sandbox: teto de chamadas por dia (horário de Brasília).</param>
/// <param name="RemainingDay">Só no sandbox: quantas chamadas ainda cabem hoje.</param>
public sealed record RateLimitInfo(int Limit, int Remaining, int Reset, int? LimitDay = null, int? RemainingDay = null)
{
    /// <summary>Lê os cabeçalhos <c>X-RateLimit-*</c>. Sem <c>X-RateLimit-Limit</c> (resposta não autenticada), nulo.</summary>
    internal static RateLimitInfo? FromHeaders(HttpResponseHeaders headers)
    {
        if (Header(headers, "X-RateLimit-Limit") is not { } limit) return null;
        return new RateLimitInfo(
            limit,
            Header(headers, "X-RateLimit-Remaining") ?? 0,
            Header(headers, "X-RateLimit-Reset") ?? 0,
            Header(headers, "X-RateLimit-Limit-Day"),
            Header(headers, "X-RateLimit-Remaining-Day"));
    }

    // Valor não inteiro ou negativo é ignorado.
    private static int? Header(HttpResponseHeaders headers, string name) =>
        headers.TryGetValues(name, out var values)
        && int.TryParse(values.FirstOrDefault()?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
}
