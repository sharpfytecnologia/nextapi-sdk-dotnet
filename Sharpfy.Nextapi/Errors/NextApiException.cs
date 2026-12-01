namespace Sharpfy.Nextapi;

/// <summary>Códigos de erro devolvidos pela NextAPI no corpo <c>{ status, code, message }</c>.</summary>
public static class NextApiErrorCodes
{
    public const int NotFound = 1000;
    public const int TokenNotProvided = 1001;
    public const int TokenInvalid = 1002;
    public const int TooManyRequests = 1003;
    public const int MissingCredits = 1004;
    /// <summary>O plano não permite a consulta em tempo real (400).</summary>
    public const int LiveSearchNotAllowed = 1005;
    /// <summary>Sem créditos para a consulta em tempo real (400).</summary>
    public const int LiveSearchMissingCredits = 1006;
    public const int InvalidCep = 1007;
    public const int RequiresPaidPlan = 1012;
    public const int ExternalProviderFailure = 1014;
    /// <summary>Limite diário do sandbox (429). Volta à meia-noite de Brasília; não é repetido sozinho.</summary>
    public const int SandboxDailyLimit = 1015;
    public const int SandboxDisabled = 1016;
    /// <summary>Monitoramento: o saldo não cobre o mês dos CNPJs novos (402). Nada foi incluído.</summary>
    public const int MonitoringInsufficientCredits = 1024;
    /// <summary>Monitoramento: o plano gratuito acompanha até 10 CNPJs (402). Nada foi incluído.</summary>
    public const int MonitoringFreePlanLimit = 1025;
    /// <summary>Acesso suspenso por pagamento em atraso da assinatura (403). <c>ActionUrl</c> leva à regularização.</summary>
    public const int PlanBlockedForNonPayment = 1026;
    /// <summary>Plano suspenso por outro motivo, como bloqueio pelo suporte (403).</summary>
    public const int PlanSuspended = 1027;
    /// <summary>Lote assíncrono: entrada inválida (400).</summary>
    public const int JobInvalidRequest = 1028;
    /// <summary>Lote assíncrono: mais CNPJs que o limite do tipo (413). Nada foi criado.</summary>
    public const int JobTooManyItems = 1029;
    /// <summary>Lote assíncrono: arquivo acima de 5 MB (413). Nada foi criado.</summary>
    public const int JobFileTooLarge = 1030;
    /// <summary>Lote assíncrono: o saldo não cobre a estimativa (402). Use <c>PermitirParcial</c> ou compre créditos.</summary>
    public const int JobInsufficientCredits = 1031;
    /// <summary>Lote assíncrono: jobs demais em andamento no workspace (409).</summary>
    public const int JobTooManyActive = 1032;
    /// <summary>Jobs: cursor inválido (400).</summary>
    public const int JobInvalidCursor = 1033;
    /// <summary>Jobs: o job já terminou e não pode ser cancelado (409).</summary>
    public const int JobNotCancelable = 1034;
    /// <summary>Jobs: o resultado expirou (410); o resumo continua em <c>Jobs.ObterAsync</c>.</summary>
    public const int JobResultExpired = 1035;
    /// <summary>Lote assíncrono: a mesma Idempotency-Key foi usada com outro corpo nas últimas 24 horas (409).</summary>
    public const int JobIdempotencyConflict = 1036;
}

/// <summary>
/// Falha numa chamada à NextAPI. A subclasse diz o que fazer; <see cref="Code"/> distingue casos com o mesmo
/// status HTTP (405 tanto para "sem créditos" quanto para "plano pago obrigatório").
/// </summary>
public class NextApiException : Exception
{
    public NextApiException(string message, int status = 0, int? code = null, string? body = null,
        string? requestId = null, TimeSpan? retryAfter = null, Exception? inner = null) : base(message, inner)
    {
        Status = status;
        Code = code;
        Body = body;
        RequestId = requestId;
        RetryAfter = retryAfter;
    }

    /// <summary>Status HTTP (0 quando a requisição nem chegou à API).</summary>
    public int Status { get; }

    /// <summary>Código de erro da NextAPI (<see cref="NextApiErrorCodes"/>), quando informado.</summary>
    public int? Code { get; }

    /// <summary>Corpo bruto da resposta de erro.</summary>
    public string? Body { get; }

    /// <summary>Cabeçalho <c>x-request-id</c>, para o suporte.</summary>
    public string? RequestId { get; }

    /// <summary>Espera indicada pelo cabeçalho <c>Retry-After</c> (sem teto).</summary>
    public TimeSpan? RetryAfter { get; }

    /// <summary>Onde o cliente resolve o problema no portal (comprar créditos, mudar de plano, regularizar o pagamento).</summary>
    public string? ActionUrl { get; private set; }

    /// <summary>Cabeçalhos <c>X-RateLimit-*</c> da resposta de erro, quando a API os enviou.</summary>
    public RateLimitInfo? RateLimit { get; private set; }

    internal NextApiException WithDetails(string? actionUrl, RateLimitInfo? rateLimit)
    {
        ActionUrl = actionUrl;
        RateLimit = rateLimit;
        return this;
    }
}

/// <summary>Chave ausente, inválida ou revogada (401/403; 400 com código 1001; 1016).</summary>
public class NextApiAuthenticationException(string message, int status = 0, int? code = null, string? body = null, string? requestId = null)
    : NextApiException(message, status, code, body, requestId);

/// <summary>
/// Conta suspensa (403): pagamento da assinatura em atraso (1026) ou plano suspenso (1027). <c>ActionUrl</c> leva à
/// regularização. Subclasse de <see cref="NextApiAuthenticationException"/>, que já tratava o 403.
/// </summary>
public sealed class NextApiAccountSuspendedException(string message, int status, int? code, string? body, string? requestId)
    : NextApiAuthenticationException(message, status, code, body, requestId);

/// <summary>
/// Sem créditos para a consulta (1004; 1006 no tempo real), para o mês dos CNPJs monitorados (1024) ou para a
/// estimativa do lote assíncrono (1031). <c>ActionUrl</c> leva à compra de créditos.
/// </summary>
public sealed class NextApiInsufficientCreditsException(string message, int status, int? code, string? body, string? requestId)
    : NextApiException(message, status, code, body, requestId);

/// <summary>O recurso exige plano pago ou créditos avulsos (1012; 1005 no tempo real), ou passou do limite do plano gratuito (1025).</summary>
public sealed class NextApiPaidPlanRequiredException(string message, int status, int? code, string? body, string? requestId)
    : NextApiException(message, status, code, body, requestId);

/// <summary>O CNPJ, CEP, sócio ou job pesquisado não existe (404), ou o resultado do job expirou (410, código 1035).</summary>
public sealed class NextApiNotFoundException(string message, int status, int? code, string? body, string? requestId)
    : NextApiException(message, status, code, body, requestId);

/// <summary>Parâmetro rejeitado pela API (400, 413) ou pelo próprio SDK antes de enviar (status 0).</summary>
public sealed class NextApiValidationException(string message, int status = 0, int? code = null, string? body = null, string? requestId = null)
    : NextApiException(message, status, code, body, requestId);

/// <summary>Conflito com o estado atual (409): jobs demais em andamento (1032), job já terminado (1034), Idempotency-Key reutilizada (1036).</summary>
public sealed class NextApiConflictException(string message, int status, int? code, string? body, string? requestId)
    : NextApiException(message, status, code, body, requestId);

/// <summary>
/// Limite de requisições (429): por minuto (1003) ou, no sandbox, diário (1015). O SDK só repete sozinho quando o
/// <c>Retry-After</c> cabe em 60 s; o limite diário (espera até a meia-noite de Brasília) sobe direto, com <c>RetryAfter</c>.
/// </summary>
public sealed class NextApiRateLimitException(string message, int status, int? code, string? body, string? requestId, TimeSpan? retryAfter)
    : NextApiException(message, status, code, body, requestId, retryAfter);

/// <summary>Falha do lado da API (5xx), inclusive a do provedor em tempo real (1014).</summary>
public sealed class NextApiServerException(string message, int status, int? code, string? body, string? requestId)
    : NextApiException(message, status, code, body, requestId);

/// <summary>Não houve resposta: rede, DNS, TLS, tempo esgotado ou redirecionamento recusado.</summary>
public sealed class NextApiConnectionException(string message, int status = 0, Exception? inner = null)
    : NextApiException(message, status, inner: inner);

/// <summary><c>Jobs.AguardarAsync</c> passou do tempo-limite sem o job terminar (status 0). O job continua rodando na API.</summary>
public sealed class NextApiTimeoutException(string message, Models.JobResponse? job = null) : NextApiException(message)
{
    /// <summary>O job na última consulta.</summary>
    public Models.JobResponse? Job { get; } = job;
}
