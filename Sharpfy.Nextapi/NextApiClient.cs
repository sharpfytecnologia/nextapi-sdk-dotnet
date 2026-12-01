using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Sharpfy.Nextapi.Resources;

namespace Sharpfy.Nextapi;

/// <summary>
/// Cliente da NextAPI. Thread-safe: crie um e reutilize (ou registre com <c>services.AddNextApi()</c>).
/// </summary>
/// <example><code>
/// using var nextapi = new NextApiClient(); // lê NEXTAPI_KEY
/// var empresa = await nextapi.Cnpj.ConsultarAsync("11.222.333/0001-81");
/// </code></example>
public sealed class NextApiClient : IDisposable
{
    public static readonly string Version =
        typeof(NextApiClient).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";

    private static readonly HashSet<int> Retryable = [429, 502, 503, 504];
    /// <summary>Maior espera de <c>Retry-After</c> que o SDK aceita para repetir sozinho. Acima disso, o erro sobe.</summary>
    private static readonly TimeSpan MaxRetryAfter = TimeSpan.FromSeconds(60);
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private readonly string _apiKey;
    private readonly string _baseUrl;
    private readonly TimeSpan _timeout;
    private readonly int _maxRetries;
    private readonly string _userAgent;
    private readonly string _clientInfo;
    private RateLimitInfo? _rateLimit;

    /// <param name="options">Configuração; nulo usa os padrões e <c>NEXTAPI_KEY</c>.</param>
    /// <param name="httpClient">
    /// <see cref="HttpClient"/> próprio (ex.: o do <c>IHttpClientFactory</c>). Sem ele, o cliente cria um que não segue
    /// redirecionamento.
    /// </param>
    public NextApiClient(NextApiOptions? options = null, HttpClient? httpClient = null)
    {
        options ??= new NextApiOptions();
        var key = (options.ApiKey ?? System.Environment.GetEnvironmentVariable("NEXTAPI_KEY") ?? "").Trim();
        if (key.Length == 0)
            throw new NextApiAuthenticationException("Chave de API não informada: defina NextApiOptions.ApiKey ou NEXTAPI_KEY.");
        _apiKey = key;
        Environment = key.StartsWith("nxa_test_", StringComparison.Ordinal) ? NextApiEnvironment.Sandbox : NextApiEnvironment.Production;
        _baseUrl = CheckBaseUrl(options.BaseUrl);
        _timeout = options.Timeout;
        _maxRetries = Math.Max(0, options.MaxRetries);
        var app = SanitizeAppInfo(options.AppInfo);
        var runtime = $"dotnet/{System.Environment.Version}";
        var ua = $"nextapi-dotnet/{Version} {runtime}";
        _userAgent = app.Length == 0 ? ua : $"{ua} {app}";
        _clientInfo = $"{runtime}; {OsName()}" + (app.Length == 0 ? "" : $"; {app}");

        if (httpClient is null)
        {
            // Não segue redirecionamento: o cabeçalho com a chave iria junto.
            _http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
            {
                Timeout = System.Threading.Timeout.InfiniteTimeSpan
            };
            _ownsHttp = true;
        }
        else
        {
            _http = httpClient;
        }

        Cnpj = new CnpjResource(this);
        Socios = new SociosResource(this);
        Ceps = new CepsResource(this);
        Empresas = new EmpresasResource(this);
        Cnaes = new CnaesResource(this);
        Estados = new EstadosResource(this);
        Municipios = new MunicipiosResource(this);
        Mercado = new MercadoResource(this);
        Creditos = new CreditosResource(this);
        Monitoramentos = new MonitoramentosResource(this);
        Jobs = new JobsResource(this);
    }

    public CnpjResource Cnpj { get; }
    public SociosResource Socios { get; }
    public CepsResource Ceps { get; }
    public EmpresasResource Empresas { get; }
    public CnaesResource Cnaes { get; }
    public EstadosResource Estados { get; }
    public MunicipiosResource Municipios { get; }
    public MercadoResource Mercado { get; }
    public CreditosResource Creditos { get; }
    public MonitoramentosResource Monitoramentos { get; }
    public JobsResource Jobs { get; }

    /// <summary>
    /// Limites da última resposta recebida por este cliente (cabeçalhos <c>X-RateLimit-*</c>), ou nulo antes da primeira.
    /// Com chamadas em paralelo, é a da que chegou por último.
    /// </summary>
    public RateLimitInfo? RateLimit => Volatile.Read(ref _rateLimit);

    /// <summary>Sandbox para chaves <c>nxa_test_</c>. O endereço é o mesmo: a API decide pela chave.</summary>
    public NextApiEnvironment Environment { get; }

    public override string ToString() => $"NextApiClient {{ BaseUrl = {_baseUrl}, Environment = {Environment} }}";

    public void Dispose()
    {
        if (_ownsHttp) _http.Dispose();
    }

    private static string CheckBaseUrl(Uri url)
    {
        if (!url.IsAbsoluteUri) throw new ArgumentException($"BaseUrl inválida: {url}");
        var local = url.IsLoopback;
        if (url.Scheme != Uri.UriSchemeHttps && !(url.Scheme == Uri.UriSchemeHttp && local))
            throw new ArgumentException("BaseUrl tem de usar https (http só para localhost): a chave vai no cabeçalho.");
        return url.GetLeftPart(UriPartial.Path).TrimEnd('/');
    }

    internal Task<T> SendAsync<T>(HttpMethod method, string path, object? body, CancellationToken cancellationToken) =>
        SendAsync<T>(new NextApiRequest(method, path) { Body = body }, cancellationToken);

    internal async Task<T> SendAsync<T>(NextApiRequest call, CancellationToken cancellationToken)
    {
        using var response = await SendCoreAsync(call, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NoContent) return default!;
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        return (await JsonSerializer.DeserializeAsync<T>(stream, Json, cancellationToken).ConfigureAwait(false))!;
    }

    /// <summary>Devolve o corpo como stream, sem ler. O tempo-limite vale só até chegarem os cabeçalhos.</summary>
    internal async Task<Stream> SendStreamAsync(NextApiRequest call, CancellationToken cancellationToken)
    {
        var response = await SendCoreAsync(call with { Stream = true }, cancellationToken).ConfigureAwait(false);
        try
        {
            // Fechar o stream libera a resposta e a conexão.
            return await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            response.Dispose();
            throw;
        }
    }

    /// <summary>Envia com as novas tentativas e devolve a resposta de sucesso (quem chama a descarta); erro vira exceção.</summary>
    private async Task<HttpResponseMessage> SendCoreAsync(NextApiRequest call, CancellationToken cancellationToken)
    {
        // Só repete o que não cobra duas vezes: leituras e POST com Idempotency-Key. O lote síncrono nunca.
        var retries = (call.Retry ?? call.Method == HttpMethod.Get) ? _maxRetries : 0;
        var payload = call.Body is null ? null : JsonSerializer.Serialize(call.Body, Json);

        for (var attempt = 0; ; attempt++)
        {
            using var request = new HttpRequestMessage(call.Method, _baseUrl + call.Path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(call.Stream ? "*/*" : "application/json"));
            request.Headers.TryAddWithoutValidation("User-Agent", _userAgent);
            request.Headers.TryAddWithoutValidation("X-NextApi-Client", $"dotnet/{Version}");
            request.Headers.TryAddWithoutValidation("X-NextApi-Client-Info", _clientInfo);
            if (call.IdempotencyKey is not null) request.Headers.TryAddWithoutValidation("Idempotency-Key", call.IdempotencyKey);
            if (payload is not null) request.Content = new StringContent(payload, Encoding.UTF8, "application/json");
            else if (call.Form is not null) request.Content = call.Form();

            HttpResponseMessage response;
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                timeout.CancelAfter(_timeout);
                try
                {
                    response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
                {
                    if (attempt < retries)
                    {
                        await Task.Delay(Backoff(attempt + 1), cancellationToken).ConfigureAwait(false);
                        continue;
                    }
                    var message = ex is OperationCanceledException
                        ? $"Sem resposta da NextAPI em {_timeout.TotalMilliseconds:0} ms."
                        : $"Falha de conexão com a NextAPI: {ex.Message}";
                    throw new NextApiConnectionException(message, inner: ex);
                }
            }

            var rateLimit = RateLimitInfo.FromHeaders(response.Headers);
            if (rateLimit is not null) Volatile.Write(ref _rateLimit, rateLimit);

            if (response.IsSuccessStatusCode) return response;
            using (response)
            {
                var status = (int)response.StatusCode;
                if (status is >= 300 and < 400)
                    throw new NextApiConnectionException(
                        $"A NextAPI respondeu com redirecionamento ({status}); o SDK não o segue para não reenviar a chave.", status);

                var wait = RetryAfter(response);
                // Retry-After acima do teto (o limite diário do sandbox, que volta à meia-noite) não é esperado: o erro sobe.
                var fits = wait is null || wait <= MaxRetryAfter;
                if (Retryable.Contains(status) && attempt < retries && fits)
                {
                    await Task.Delay(wait ?? Backoff(attempt + 1), cancellationToken).ConfigureAwait(false);
                    continue;
                }
                throw await ToException(response, wait, rateLimit, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static async Task<NextApiException> ToException(HttpResponseMessage response, TimeSpan? wait, RateLimitInfo? rateLimit,
        CancellationToken ct)
    {
        var status = (int)response.StatusCode;
        var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        int? code = null;
        string? message = null, actionUrl = null;
        try
        {
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                if (doc.RootElement.TryGetProperty("code", out var c) && c.TryGetInt32(out var n)) code = n;
                if (doc.RootElement.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String) message = m.GetString();
                if (doc.RootElement.TryGetProperty("actionUrl", out var a) && a.ValueKind == JsonValueKind.String) actionUrl = a.GetString();
            }
        }
        catch (JsonException)
        {
            // Corpo que não é JSON fica só em Body.
        }
        message = string.IsNullOrEmpty(message) ? $"HTTP {status}" : message;
        var requestId = response.Headers.TryGetValues("x-request-id", out var ids) ? ids.FirstOrDefault() : null;

        NextApiException error = code switch
        {
            NextApiErrorCodes.TokenNotProvided or NextApiErrorCodes.TokenInvalid or NextApiErrorCodes.SandboxDisabled
                => new NextApiAuthenticationException(message, status, code, text, requestId),
            NextApiErrorCodes.PlanBlockedForNonPayment or NextApiErrorCodes.PlanSuspended
                => new NextApiAccountSuspendedException(message, status, code, text, requestId),
            NextApiErrorCodes.MissingCredits or NextApiErrorCodes.LiveSearchMissingCredits or NextApiErrorCodes.MonitoringInsufficientCredits
                or NextApiErrorCodes.JobInsufficientCredits
                => new NextApiInsufficientCreditsException(message, status, code, text, requestId),
            NextApiErrorCodes.RequiresPaidPlan or NextApiErrorCodes.LiveSearchNotAllowed or NextApiErrorCodes.MonitoringFreePlanLimit
                => new NextApiPaidPlanRequiredException(message, status, code, text, requestId),
            NextApiErrorCodes.TooManyRequests or NextApiErrorCodes.SandboxDailyLimit
                => new NextApiRateLimitException(message, status, code, text, requestId, wait),
            NextApiErrorCodes.JobInvalidRequest or NextApiErrorCodes.JobTooManyItems or NextApiErrorCodes.JobFileTooLarge
                or NextApiErrorCodes.JobInvalidCursor
                => new NextApiValidationException(message, status, code, text, requestId),
            NextApiErrorCodes.JobTooManyActive or NextApiErrorCodes.JobNotCancelable or NextApiErrorCodes.JobIdempotencyConflict
                => new NextApiConflictException(message, status, code, text, requestId),
            NextApiErrorCodes.JobResultExpired
                => new NextApiNotFoundException(message, status, code, text, requestId),
            _ => status switch
            {
                401 or 403 => new NextApiAuthenticationException(message, status, code, text, requestId),
                404 or 410 => new NextApiNotFoundException(message, status, code, text, requestId),
                409 => new NextApiConflictException(message, status, code, text, requestId),
                429 => new NextApiRateLimitException(message, status, code, text, requestId, wait),
                >= 500 => new NextApiServerException(message, status, code, text, requestId),
                400 or 413 or 422 => new NextApiValidationException(message, status, code, text, requestId),
                _ => new NextApiException(message, status, code, text, requestId),
            },
        };
        return error.WithDetails(string.IsNullOrEmpty(actionUrl) ? null : actionUrl, rateLimit);
    }

    /// <summary><c>Retry-After</c> em segundos ou data HTTP, sem teto (quem decide se repete é o laço de tentativas).</summary>
    private static TimeSpan? RetryAfter(HttpResponseMessage response)
    {
        var header = response.Headers.RetryAfter;
        TimeSpan? wait = header?.Delta ?? (header?.Date is { } date ? date - DateTimeOffset.UtcNow : null);
        if (wait is null) return null;
        return wait < TimeSpan.Zero ? TimeSpan.Zero : wait;
    }

    private static TimeSpan Backoff(int attempt)
    {
        var baseMs = Math.Min(8000, 500 * Math.Pow(2, attempt - 1));
        return TimeSpan.FromMilliseconds(baseMs / 2 + Random.Shared.NextDouble() * baseMs / 2);
    }
    /// <summary>Só caracteres seguros num cabeçalho: CR/LF ou espaço no AppInfo quebrariam a requisição.</summary>
    internal static string SanitizeAppInfo(string? info)
    {
        var sb = new StringBuilder();
        foreach (var ch in info ?? "")
            if (sb.Length < 64 && (ch is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' || "._/@+-".IndexOf(ch) >= 0))
                sb.Append(ch);
        return sb.ToString();
    }

    private static string OsName() =>
        RuntimeInformation.IsOSPlatform(OSPlatform.Linux) ? "linux"
        : RuntimeInformation.IsOSPlatform(OSPlatform.OSX) ? "darwin"
        : RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "windows"
        : "other";
}

/// <summary>Uma chamada à API, montada pelos recursos.</summary>
internal sealed record NextApiRequest(HttpMethod Method, string Path)
{
    /// <summary>Corpo JSON.</summary>
    public object? Body { get; init; }

    /// <summary>Corpo montado a cada tentativa (multipart), já que o conteúdo é descartado com a requisição.</summary>
    public Func<HttpContent>? Form { get; init; }

    public string? IdempotencyKey { get; init; }

    /// <summary>Pode repetir em falha transitória. Padrão: só GET.</summary>
    public bool? Retry { get; init; }

    public bool Stream { get; init; }
}

public enum NextApiEnvironment
{
    Production,
    Sandbox,
}
