using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Sharpfy.Nextapi;

/// <summary>
/// Verificação da assinatura dos webhooks da NextAPI (monitoramento e lotes assíncronos <c>job.*</c>).
/// Cabeçalho <c>X-Nextapi-Signature: t=&lt;unix&gt;,v1=&lt;hex&gt;[,v1=&lt;hex&gt;]</c>: HMAC-SHA256 do segredo do endereço
/// sobre <c>t + "." + corpo</c>, com os bytes exatos recebidos. Na rotação do segredo vêm duas assinaturas; vale qualquer uma.
/// </summary>
public static class NextApiWebhooks
{
    /// <summary>Nome do cabeçalho com a assinatura.</summary>
    public const string SignatureHeader = "X-Nextapi-Signature";

    /// <summary>Tolerância padrão entre <c>t</c> e agora, em segundos (5 minutos), contra reenvio de aviso antigo.</summary>
    public const int ToleranciaPadraoSegundos = 300;

    /// <summary>
    /// Confere a assinatura de um aviso de webhook. Devolve <c>false</c> (sem lançar) para assinatura errada, vencida ou
    /// cabeçalho malformado. Passe o corpo <b>cru</b>, antes de interpretar o JSON: qualquer byte a mais muda a assinatura.
    /// </summary>
    /// <param name="corpo">Corpo da requisição, como chegou (texto UTF-8).</param>
    /// <param name="cabecalho">Valor de <c>X-Nextapi-Signature</c>.</param>
    /// <param name="segredo">Segredo do endereço.</param>
    /// <param name="toleranciaSegundos">Diferença máxima entre <c>t</c> e agora. Padrão 300.</param>
    /// <param name="agora">"Agora" (para testes). Padrão: o relógio do sistema.</param>
    public static bool VerificarAssinatura(string corpo, string? cabecalho, string segredo,
        int toleranciaSegundos = ToleranciaPadraoSegundos, DateTimeOffset? agora = null) =>
        VerificarAssinatura(Encoding.UTF8.GetBytes(corpo ?? ""), cabecalho, [segredo], toleranciaSegundos, agora);

    /// <summary>Como a outra sobrecarga, aceitando vários segredos (durante a sua própria troca de segredo).</summary>
    public static bool VerificarAssinatura(string corpo, string? cabecalho, IEnumerable<string> segredos,
        int toleranciaSegundos = ToleranciaPadraoSegundos, DateTimeOffset? agora = null) =>
        VerificarAssinatura(Encoding.UTF8.GetBytes(corpo ?? ""), cabecalho, segredos, toleranciaSegundos, agora);

    /// <summary>Como a outra sobrecarga, com o corpo em bytes, exatamente como chegou.</summary>
    public static bool VerificarAssinatura(ReadOnlySpan<byte> corpo, string? cabecalho, string segredo,
        int toleranciaSegundos = ToleranciaPadraoSegundos, DateTimeOffset? agora = null) =>
        VerificarAssinatura(corpo, cabecalho, [segredo], toleranciaSegundos, agora);

    /// <summary>Como a outra sobrecarga, com o corpo em bytes e vários segredos.</summary>
    public static bool VerificarAssinatura(ReadOnlySpan<byte> corpo, string? cabecalho, IEnumerable<string> segredos,
        int toleranciaSegundos = ToleranciaPadraoSegundos, DateTimeOffset? agora = null)
    {
        if (string.IsNullOrEmpty(cabecalho) || segredos is null) return false;
        long? timestamp = null;
        var signatures = new List<byte[]>();
        foreach (var part in cabecalho.Split(','))
        {
            var eq = part.IndexOf('=');
            if (eq <= 0) continue;
            var key = part[..eq].Trim();
            var value = part[(eq + 1)..].Trim();
            if (key == "t" && value.Length > 0 && value.All(char.IsAsciiDigit)
                && long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var t))
                timestamp = t;
            else if (key == "v1" && value.Length == 64 && value.All(char.IsAsciiHexDigit))
                signatures.Add(Convert.FromHexString(value));
        }
        if (timestamp is null || signatures.Count == 0) return false;

        var now = (agora ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds();
        if (Math.Abs(now - timestamp.Value) > toleranciaSegundos) return false;

        var prefix = Encoding.ASCII.GetBytes($"{timestamp.Value.ToString(CultureInfo.InvariantCulture)}.");
        var payload = new byte[prefix.Length + corpo.Length];
        prefix.CopyTo(payload, 0);
        corpo.CopyTo(payload.AsSpan(prefix.Length));

        foreach (var secret in segredos)
        {
            if (string.IsNullOrEmpty(secret)) continue;
            var expected = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), payload);
            foreach (var signature in signatures)
                if (CryptographicOperations.FixedTimeEquals(expected, signature)) return true;
        }
        return false;
    }
}
