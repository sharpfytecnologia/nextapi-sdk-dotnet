using System.Net;
using System.Text.Json;
using Sharpfy.Nextapi.Resources;

namespace Sharpfy.Nextapi.Tests;

/// <summary>Contrato compartilhado pelos seis SDKs (sdks/contract/cases.json).</summary>
public class ContractTests
{
    private const string Key = "nxa_test_0123456789abcdef";
    private static readonly JsonElement Contract = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "cases.json"))).RootElement;

    private sealed class Fake(Func<HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, string? Body)> Seen { get; } = [];
        public Func<HttpResponseMessage> Respond { get; set; } = respond;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Seen.Add((request, request.Content is null ? null : await request.Content.ReadAsStringAsync(ct)));
            return Respond();
        }
    }

    /// <summary>Respostas em sequência, uma por requisição.</summary>
    private static Func<HttpResponseMessage> Seq(params Func<HttpResponseMessage>[] items)
    {
        var queue = new Queue<Func<HttpResponseMessage>>(items);
        return () => queue.Count > 0 ? queue.Dequeue()() : throw new InvalidOperationException("requisição a mais");
    }

    private static HttpResponseMessage Json(string body, int status = 200, Dictionary<string, string>? headers = null)
    {
        var r = new HttpResponseMessage((HttpStatusCode)status) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") };
        foreach (var (k, v) in headers ?? []) r.Headers.TryAddWithoutValidation(k, v);
        return r;
    }

    private static NextApiClient Client(HttpMessageHandler handler, int maxRetries = 2, TimeSpan? timeout = null) =>
        new(new NextApiOptions { ApiKey = Key, MaxRetries = maxRetries, Timeout = timeout ?? TimeSpan.FromSeconds(30) },
            new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan });

    private static string? S(JsonElement o, string n) => o.TryGetProperty(n, out var v) ? v.ValueKind == JsonValueKind.String ? v.GetString() : v.ToString() : null;
    private static int? I(JsonElement o, string n) => o.TryGetProperty(n, out var v) ? v.GetInt32() : null;
    private static double D(JsonElement o, string n) => o.GetProperty(n).GetDouble();
    private static bool? B(JsonElement o, string n) => o.TryGetProperty(n, out var v) ? v.GetBoolean() : null;
    private static IEnumerable<string>? Strs(JsonElement o, string n) =>
        o.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().Select(x => x.GetString()!).ToList() : null;
    private static DateOnly? Date(JsonElement o, string n) => S(o, n) is { } s ? DateOnly.Parse(s) : null;

    private static CriarLoteOpcoes LoteOpcoes(JsonElement o) => new()
    {
        Referencia = S(o, "referencia"), PermitirParcial = B(o, "permitirParcial"),
        IdempotencyKey = S(o, "idempotencyKey"), GerarIdempotencyKey = B(o, "gerarIdempotencyKey") == true,
    };

    private static CriarLoteTempoRealOpcoes LoteTempoRealOpcoes(JsonElement o) => new()
    {
        Referencia = S(o, "referencia"), PermitirParcial = B(o, "permitirParcial"),
        IdempotencyKey = S(o, "idempotencyKey"), GerarIdempotencyKey = B(o, "gerarIdempotencyKey") == true,
        ToleranceDays = I(o, "toleranceDays"),
    };

    private static async Task<object?> R<T>(Task<T> task) => await task;
    private static async Task<object?> R(Task task)
    {
        await task;
        return null;
    }

    /// <summary>Traduz a chamada canônica (camelCase, argumentos em JSON) para a API do SDK .NET.</summary>
    private static Task<object?> Invoke(NextApiClient api, string call, JsonElement args)
    {
        var a = args.EnumerateArray().ToArray();
        static bool IsRepeat(JsonElement x) => x.ValueKind == JsonValueKind.Object && x.TryGetProperty("$repeat", out _);
        JsonElement o = a.Length > 0 && a[^1].ValueKind == JsonValueKind.Object && !IsRepeat(a[^1]) ? a[^1] : JsonDocument.Parse("{}").RootElement;
        string Str(int i) => a[i].GetString()!;
        // {"$repeat": x, "count": n} vira uma lista com n cópias de x.
        IEnumerable<string> List(int i) => IsRepeat(a[i])
            ? Enumerable.Repeat(a[i].GetProperty("$repeat").GetString()!, a[i].GetProperty("count").GetInt32())
            : a[i].EnumerateArray().Select(x => x.GetString()!);
        return call switch
        {
            "cnpj.consultar" => R(api.Cnpj.ConsultarAsync(Str(0), I(o, "toleranceDays"))),
            "cnpj.consultarAoVivo" => R(api.Cnpj.ConsultarAoVivoAsync(Str(0))),
            "cnpj.obterSimples" => R(api.Cnpj.ObterSimplesAsync(Str(0), I(o, "toleranceDays"))),
            "cnpj.obterInscricoesEstaduais" => R(api.Cnpj.ObterInscricoesEstaduaisAsync(Str(0))),
            "cnpj.obterConformidade" => R(api.Cnpj.ObterConformidadeAsync(Str(0))),
            "cnpj.obterRelacionamentos" => R(api.Cnpj.ObterRelacionamentosAsync(Str(0), I(o, "page"), I(o, "pageSize"), B(o, "incluirInativas"))),
            "cnpj.consultarLote" => R(api.Cnpj.ConsultarLoteAsync(List(0))),
            "cnpj.obterSimplesLote" => R(api.Cnpj.ObterSimplesLoteAsync(List(0))),
            "socios.listarEmpresas" => R(api.Socios.ListarEmpresasAsync(Str(0), I(o, "page"), I(o, "pageSize"), B(o, "incluirInativas"))),
            "ceps.consultar" => R(api.Ceps.ConsultarAsync(Str(0))),
            "ceps.buscar" => R(api.Ceps.BuscarAsync(new CepFiltro
            {
                Uf = S(o, "uf"), IdMunicipio = I(o, "idMunicipio"), NomeMunicipio = S(o, "nomeMunicipio"),
                Logradouro = S(o, "logradouro"), Q = S(o, "q"), Page = I(o, "page"), PageSize = I(o, "pageSize"),
            })),
            "ceps.buscarProximos" => R(api.Ceps.BuscarProximosAsync(D(o, "latitude"), D(o, "longitude"), D(o, "raioMetro"), I(o, "page"), I(o, "pageSize"))),
            "ceps.buscarProximosDoCep" => R(api.Ceps.BuscarProximosDoCepAsync(Str(0), D(o, "raioMetro"), I(o, "page"), I(o, "pageSize"))),
            "empresas.pesquisar" => R(api.Empresas.PesquisarAsync(new EmpresaFiltro
            {
                Q = S(o, "q"), Uf = S(o, "uf"), CodigoMunicipio = S(o, "codigoMunicipio"), CnpjRaiz = S(o, "cnpjRaiz"),
                Cnpj = S(o, "cnpj"), DataAberturaInicio = Date(o, "dataAberturaInicio"), DataAberturaFim = Date(o, "dataAberturaFim"),
                CodigoSituacaoCadastral = S(o, "codigoSituacaoCadastral"), Ceps = S(o, "ceps"), Cnaes = S(o, "cnaes"),
                Page = I(o, "page"), PageSize = I(o, "pageSize"),
            })),
            "cnaes.listar" => R(api.Cnaes.ListarAsync(I(o, "page"), I(o, "pageSize"))),
            "estados.listar" => R(api.Estados.ListarAsync(I(o, "page"), I(o, "pageSize"))),
            "municipios.listar" => R(api.Municipios.ListarAsync(S(o, "uf"), I(o, "page"), I(o, "pageSize"))),
            "municipios.obterPorId" => R(api.Municipios.ObterPorIdAsync(a[0].GetInt32())),
            "mercado.obterCnae" => R(api.Mercado.ObterCnaeAsync(Str(0), S(o, "uf"), I(o, "meses"))),
            "mercado.obterMunicipio" => R(api.Mercado.ObterMunicipioAsync(a[0].GetInt32())),
            "mercado.obterIndicador" => R(api.Mercado.ObterIndicadorAsync(Str(0), S(o, "inicio"), S(o, "fim"))),
            "creditos.consultar" => R(api.Creditos.ConsultarAsync()),
            "monitoramentos.incluir" => R(api.Monitoramentos.IncluirAsync(List(0), Strs(o, "eventos"), S(o, "cadencia"), Strs(o, "canais"))),
            "monitoramentos.listar" => R(api.Monitoramentos.ListarAsync(I(o, "page"), I(o, "pageSize"))),
            "monitoramentos.remover" => R(api.Monitoramentos.RemoverAsync(Str(0))),
            "monitoramentos.listarEventos" => R(api.Monitoramentos.ListarEventosAsync(S(o, "cursor"), S(o, "tipo"), S(o, "desde"), I(o, "limite"))),
            "cnpj.criarLote" => R(api.Cnpj.CriarLoteAsync(List(0), LoteOpcoes(o))),
            "cnpj.criarLoteTempoReal" => R(api.Cnpj.CriarLoteTempoRealAsync(List(0), LoteTempoRealOpcoes(o))),
            "cnpj.criarLoteCsv" => R(api.Cnpj.CriarLoteCsvAsync(Str(0), LoteOpcoes(o))),
            "cnpj.criarLoteTempoRealCsv" => R(api.Cnpj.CriarLoteTempoRealCsvAsync(Str(0), LoteTempoRealOpcoes(o))),
            "jobs.listar" => R(api.Jobs.ListarAsync(S(o, "estado"), S(o, "tipo"), S(o, "cursor"), I(o, "limite"))),
            "jobs.obter" => R(api.Jobs.ObterAsync(Str(0))),
            "jobs.listarItens" => R(api.Jobs.ListarItensAsync(Str(0), S(o, "cursor"), S(o, "situacao"), I(o, "limite"))),
            "jobs.baixarResultado" => R(api.Jobs.BaixarResultadoAsync(Str(0), S(o, "formato"))),
            "jobs.cancelar" => R(api.Jobs.CancelarAsync(Str(0))),
            _ => throw new InvalidOperationException($"SDK sem {call}"),
        };
    }

    public static IEnumerable<object[]> Cases() => Contract.GetProperty("cases").EnumerateArray().Select(c => new object[] { S(c, "id")!, c.GetRawText() });
    public static IEnumerable<object[]> Invalid() => Contract.GetProperty("invalid").EnumerateArray().Select(c => new object[] { S(c, "reason")!, c.GetRawText() });
    public static IEnumerable<object[]> Errors() => Contract.GetProperty("errors").EnumerateArray().Select(c => new object[] { $"{I(c, "status")}/{I(c.GetProperty("body"), "code")}", c.GetRawText() });

    [Theory, MemberData(nameof(Cases))]
    public async Task Caso(string id, string raw)
    {
        var c = JsonDocument.Parse(raw).RootElement;
        var responseText = S(c, "responseText");
        var fake = new Fake(() => I(c, "status") == 204
            ? new HttpResponseMessage(HttpStatusCode.NoContent)
            : responseText is not null
                ? new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(responseText, System.Text.Encoding.UTF8, S(c, "responseContentType")!.Split(';')[0]),
                }
                : Json(c.GetProperty("response").GetRawText(), I(c, "status") ?? 200));
        var result = await Invoke(Client(fake), S(c, "call") ?? id, c.GetProperty("args"));

        var (request, body) = Assert.Single(fake.Seen);
        Assert.Equal(S(c, "method"), request.Method.Method);
        Assert.Equal("https://api.nextapi.com.br", request.RequestUri!.GetLeftPart(UriPartial.Authority));
        Assert.Equal(S(c, "path"), request.RequestUri.AbsolutePath);
        var expected = c.GetProperty("query").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString());
        var actual = System.Web.HttpUtility.ParseQueryString(request.RequestUri.Query);
        Assert.Equal(expected.OrderBy(x => x.Key), actual.AllKeys.Select(k => new KeyValuePair<string, string?>(k!, actual[k])).OrderBy(x => x.Key));
        Assert.Equal($"Bearer {Key}", request.Headers.Authorization!.ToString());
        Assert.Matches(@"^nextapi-dotnet/\d+\.\d+\.\d+ dotnet/", string.Join(" ", request.Headers.UserAgent));
        Assert.Matches(S(Contract.GetProperty("headers"), "client")!, Assert.Single(request.Headers.GetValues("X-NextApi-Client")));
        Assert.Matches(S(Contract.GetProperty("headers"), "info")!, Assert.Single(request.Headers.GetValues("X-NextApi-Client-Info")));
        var requestHeaders = c.TryGetProperty("requestHeaders", out var rh) ? rh.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()) : [];
        foreach (var (name, value) in requestHeaders) Assert.Equal(value, Assert.Single(request.Headers.GetValues(name)));
        if (!requestHeaders.ContainsKey("Idempotency-Key")) Assert.False(request.Headers.Contains("Idempotency-Key"));

        if (c.TryGetProperty("multipart", out var multipart))
        {
            var contentType = request.Content!.Headers.ContentType!.ToString();
            Assert.Matches("^multipart/form-data; boundary=[^\"]", contentType);
            Assert.Matches("name=\"arquivo\"; filename=\"[^\"]+\"", body);
            Assert.Contains(S(multipart, "arquivo")!, body);
            var fields = multipart.TryGetProperty("fields", out var f) ? f.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()) : [];
            foreach (var (name, value) in fields) Assert.Contains($"name=\"{name}\"\r\n\r\n{value}\r\n", body);
            foreach (var name in new[] { "referencia", "permitirParcial", "toleranceDays" })
                if (!fields.ContainsKey(name)) Assert.DoesNotContain($"name=\"{name}\"", body);
        }
        else if (c.TryGetProperty("body", out var expectedBody))
        {
            Assert.Equal("application/json", request.Content!.Headers.ContentType!.MediaType);
            Assert.Equal(JsonSerializer.Serialize(expectedBody), JsonSerializer.Serialize(JsonDocument.Parse(body!).RootElement));
        }
        else Assert.Null(body);

        if (responseText is not null)
        {
            await using var stream = Assert.IsAssignableFrom<Stream>(result);
            using var reader = new StreamReader(stream);
            Assert.Equal(responseText, await reader.ReadToEndAsync());
        }
        else if (I(c, "status") != 204) Assert.NotNull(result);
    }

    [Fact]
    public async Task AppInfoEFiltradoAntesDosCabecalhos()
    {
        var spec = Contract.GetProperty("headers").GetProperty("appInfo");
        var fake = new Fake(() => Json("{}"));
        var api = new NextApiClient(new NextApiOptions { ApiKey = Key, AppInfo = S(spec, "input") }, new HttpClient(fake));
        await api.Creditos.ConsultarAsync();
        var (request, _) = Assert.Single(fake.Seen);
        var sanitized = S(spec, "sanitized")!;
        Assert.EndsWith(" " + sanitized, string.Join(" ", request.Headers.GetValues("User-Agent")));
        var info = Assert.Single(request.Headers.GetValues("X-NextApi-Client-Info"));
        Assert.EndsWith("; " + sanitized, info);
        Assert.Matches(S(Contract.GetProperty("headers"), "info")!, info);
    }

    [Theory, MemberData(nameof(Invalid))]
    public async Task EntradaInvalidaNaoChegaAApi(string reason, string raw)
    {
        _ = reason;
        var c = JsonDocument.Parse(raw).RootElement;
        var fake = new Fake(() => Json("{}"));
        var error = await Assert.ThrowsAsync<NextApiValidationException>(() => Invoke(Client(fake), S(c, "call")!, c.GetProperty("args")));
        Assert.Equal(0, error.Status);
        Assert.Empty(fake.Seen);
    }

    [Fact]
    public async Task EntradasAceitas()
    {
        foreach (var c in Contract.GetProperty("valid").EnumerateArray())
        {
            var fake = new Fake(() => Json("{}"));
            await Invoke(Client(fake), S(c, "call")!, c.GetProperty("args"));
            Assert.Equal(S(c, "path"), fake.Seen[0].Request.RequestUri!.AbsolutePath);
        }
    }

    private static readonly Dictionary<string, Type> Classes = new()
    {
        ["authentication"] = typeof(NextApiAuthenticationException),
        ["accountSuspended"] = typeof(NextApiAccountSuspendedException),
        ["conflict"] = typeof(NextApiConflictException),
        ["insufficientCredits"] = typeof(NextApiInsufficientCreditsException),
        ["paidPlanRequired"] = typeof(NextApiPaidPlanRequiredException),
        ["notFound"] = typeof(NextApiNotFoundException),
        ["validation"] = typeof(NextApiValidationException),
        ["rateLimit"] = typeof(NextApiRateLimitException),
        ["server"] = typeof(NextApiServerException),
    };

    [Theory, MemberData(nameof(Errors))]
    public async Task Erro(string name, string raw)
    {
        _ = name;
        var c = JsonDocument.Parse(raw).RootElement;
        var body = c.GetProperty("body");
        var headers = c.TryGetProperty("headers", out var h)
            ? h.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!)
            : new() { ["x-request-id"] = "req-1", ["Retry-After"] = "0" };
        var fake = new Fake(() => Json(body.GetRawText(), I(c, "status")!.Value, headers));
        var error = await Assert.ThrowsAnyAsync<NextApiException>(() => Client(fake).Cnpj.ConsultarAsync("11222333000181"));
        Assert.IsType(Classes[S(c, "error")!], error);
        if (S(c, "error") == "accountSuspended") Assert.IsAssignableFrom<NextApiAuthenticationException>(error); // continua de autenticação
        Assert.Equal(S(c, "actionUrl"), error.ActionUrl);
        if (I(c, "retryAfterSeconds") is { } seconds) Assert.Equal(TimeSpan.FromSeconds(seconds), error.RetryAfter);
        Assert.Equal(I(c, "status"), error.Status);
        Assert.Equal(I(body, "code"), error.Code);
        Assert.Equal(S(body, "message"), error.Message);
        Assert.Equal("req-1", error.RequestId);
        Assert.Equal(B(c, "retryable") == true ? 3 : 1, fake.Seen.Count);
    }

    [Fact]
    public async Task RetryDe503DevolveO200()
    {
        var n = 0;
        var fake = new Fake(() => n++ == 0 ? Json("{}", 503, new() { ["Retry-After"] = "0" }) : Json("""{"cnpj":"1"}"""));
        var result = await Client(fake).Cnpj.ConsultarAsync("11222333000181");
        Assert.Equal("1", result.Cnpj);
        Assert.Equal(2, fake.Seen.Count);
    }

    [Fact]
    public async Task LoteNuncaERepetido()
    {
        var fake = new Fake(() => Json("""{"code":1014,"message":"x"}""", 503, new() { ["Retry-After"] = "0" }));
        await Assert.ThrowsAsync<NextApiServerException>(() => Client(fake).Cnpj.ConsultarLoteAsync(["11222333000181"]));
        Assert.Single(fake.Seen);
    }

    private const string UuidV4 = "^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$";

    [Fact]
    public async Task LoteAssincronoComIdempotencyKeyERepetidoComAMesmaChave()
    {
        var id = S(Contract.GetProperty("wait"), "id")!;
        var fake = new Fake(Seq(() => Json("""{"code":1014,"message":"x"}""", 503, new() { ["Retry-After"] = "0" }),
            () => Json($$"""{"id":"{{id}}","estado":"recebido"}""", 202)));
        var job = await Client(fake).Cnpj.CriarLoteAsync(["11222333000181"], new CriarLoteOpcoes { GerarIdempotencyKey = true });
        Assert.Equal(id, job.Id);
        Assert.Equal(2, fake.Seen.Count);
        var keys = fake.Seen.Select(x => Assert.Single(x.Request.Headers.GetValues("Idempotency-Key"))).ToList();
        Assert.Matches(UuidV4, keys[0]);
        Assert.Equal(keys[0], keys[1]);
        Assert.Equal(fake.Seen[0].Body, fake.Seen[1].Body);
    }

    [Fact]
    public async Task LoteCsvComIdempotencyKeyRemontaOCorpoNaNovaTentativa()
    {
        var fake = new Fake(Seq(() => Json("{}", 503, new() { ["Retry-After"] = "0" }), () => Json("{}", 202)));
        await Client(fake).Cnpj.CriarLoteCsvAsync(new MemoryStream("cnpj\n11222333000181\n"u8.ToArray()), new CriarLoteOpcoes { IdempotencyKey = "k1" });
        Assert.Equal(2, fake.Seen.Count);
        Assert.All(fake.Seen, x => Assert.Contains("11222333000181", x.Body));
    }

    [Fact]
    public async Task LoteAssincronoSemIdempotencyKeyNuncaERepetido()
    {
        var fake = new Fake(() => Json("""{"code":1014,"message":"x"}""", 503, new() { ["Retry-After"] = "0" }));
        await Assert.ThrowsAsync<NextApiServerException>(() => Client(fake).Cnpj.CriarLoteAsync(["11222333000181"]));
        Assert.Single(fake.Seen);
        Assert.False(fake.Seen[0].Request.Headers.Contains("Idempotency-Key"));
    }

    [Fact]
    public async Task CancelamentoDeJobNuncaERepetido()
    {
        var fake = new Fake(() => Json("{}", 503, new() { ["Retry-After"] = "0" }));
        await Assert.ThrowsAsync<NextApiServerException>(() => Client(fake).Jobs.CancelarAsync(S(Contract.GetProperty("wait"), "id")!));
        Assert.Single(fake.Seen);
    }

    private static RateLimitInfo? Expected(JsonElement o) =>
        new(I(o, "limit")!.Value, I(o, "remaining")!.Value, I(o, "reset")!.Value, NullableInt(o, "limitDay"), NullableInt(o, "remainingDay"));

    private static int? NullableInt(JsonElement o, string n) => o.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : null;

    [Fact]
    public async Task RateLimitDaUltimaRespostaNoClienteENoErro()
    {
        var rl = Contract.GetProperty("rateLimit");
        Dictionary<string, string> H(string n) => rl.GetProperty(n).EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()!);
        var fake = new Fake(Seq(() => Json("{}", 200, H("headers")), () => Json("{}", 200, H("productionHeaders")),
            () => Json("""{"code":1000,"message":"x"}""", 404, H("headers"))));
        var api = Client(fake);
        Assert.Null(api.RateLimit);
        await api.Creditos.ConsultarAsync();
        Assert.Equal(Expected(rl.GetProperty("expected")), api.RateLimit);
        await api.Creditos.ConsultarAsync();
        Assert.Equal(Expected(rl.GetProperty("productionExpected")), api.RateLimit);
        Assert.Null(api.RateLimit!.LimitDay);
        var error = await Assert.ThrowsAsync<NextApiNotFoundException>(() => api.Creditos.ConsultarAsync());
        Assert.Equal(Expected(rl.GetProperty("expected")), error.RateLimit);
        Assert.Equal(Expected(rl.GetProperty("expected")), api.RateLimit);
    }

    [Fact]
    public async Task RateLimitIgnoraValorInvalidoESemLimitENulo()
    {
        var fake = new Fake(Seq(() => Json("{}", 200, new() { ["x-ratelimit-limit"] = "60", ["X-RateLimit-Remaining"] = "-1", ["X-RateLimit-Reset"] = "1.5" }),
            () => Json("{}", 200, new() { ["X-RateLimit-Remaining"] = "5" })));
        var api = Client(fake);
        await api.Creditos.ConsultarAsync();
        Assert.Equal(new RateLimitInfo(60, 0, 0), api.RateLimit);
        await api.Creditos.ConsultarAsync();
        Assert.Equal(new RateLimitInfo(60, 0, 0), api.RateLimit); // resposta sem X-RateLimit-Limit não apaga a anterior
    }

    [Fact]
    public async Task IterarItensSegueOCursor()
    {
        var pg = Contract.GetProperty("pagination");
        Assert.Equal("jobs.iterarItens", S(pg, "call"));
        var pages = pg.GetProperty("pages").EnumerateArray().ToList();
        var fake = new Fake(Seq(pages.Select(p => (Func<HttpResponseMessage>)(() => Json(p.GetProperty("response").GetRawText()))).ToArray()));
        var args = pg.GetProperty("args");
        var o = args[1];
        var positions = new List<int>();
        await foreach (var item in Client(fake).Jobs.IterarItensAsync(args[0].GetString()!, S(o, "situacao"), I(o, "limite")))
            positions.Add(item.Posicao!.Value);
        Assert.Equal(pg.GetProperty("positions").EnumerateArray().Select(x => x.GetInt32()), positions);
        Assert.Equal(pages.Count, fake.Seen.Count);
        for (var i = 0; i < pages.Count; i++)
        {
            var expected = pages[i].GetProperty("query").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString());
            var actual = System.Web.HttpUtility.ParseQueryString(fake.Seen[i].Request.RequestUri!.Query);
            Assert.Equal(expected.OrderBy(x => x.Key), actual.AllKeys.Select(k => new KeyValuePair<string, string?>(k!, actual[k])).OrderBy(x => x.Key));
        }
    }

    [Fact]
    public void IterarItensValidaOIdNaChamada() =>
        Assert.Throws<NextApiValidationException>(() => Client(new Fake(() => Json("{}"))).Jobs.IterarItensAsync("../x"));

    [Fact]
    public async Task AguardarConsultaAteUmEstadoFinal()
    {
        var w = Contract.GetProperty("wait");
        var id = S(w, "id")!;
        var sequence = w.GetProperty("sequence").EnumerateArray().Select(x => x.GetString()!).ToList();
        var fake = new Fake(Seq(sequence.Select(e => (Func<HttpResponseMessage>)(() => Json($$"""{"id":"{{id}}","estado":"{{e}}"}"""))).ToArray()));
        var estados = new List<string>();
        var job = await Client(fake).Jobs.AguardarAsync(id, new AguardarJobOpcoes
        {
            Intervalo = TimeSpan.FromMilliseconds(1),
            AoAtualizar = j => estados.Add(j.Estado!),
        });
        Assert.Equal(sequence[^1], job.Estado);
        Assert.Contains(job.Estado, w.GetProperty("final").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal(sequence, estados);
        Assert.Equal(sequence.Count, fake.Seen.Count);
        Assert.All(fake.Seen, x => Assert.Equal($"/v1/jobs/{id}", x.Request.RequestUri!.AbsolutePath));
    }

    [Fact]
    public async Task AguardarComTempoEsgotadoLancaTimeout()
    {
        var id = S(Contract.GetProperty("wait"), "id")!;
        var fake = new Fake(() => Json($$"""{"id":"{{id}}","estado":"processando"}"""));
        var error = await Assert.ThrowsAsync<NextApiTimeoutException>(() => Client(fake).Jobs.AguardarAsync(id, new AguardarJobOpcoes
        {
            Intervalo = TimeSpan.FromMilliseconds(1),
            Timeout = TimeSpan.FromMilliseconds(50),
        }));
        Assert.Equal(0, error.Status);
        Assert.Contains(id, error.Message);
        Assert.Contains("processando", error.Message);
        Assert.Equal("processando", error.Job!.Estado);
    }

    public static IEnumerable<object[]> WebhookVectors() =>
        Contract.GetProperty("webhooks").GetProperty("vectors").EnumerateArray().Select(v => new object[] { S(v, "id")!, v.GetRawText() });

    [Theory, MemberData(nameof(WebhookVectors))]
    public void WebhookAssinatura(string id, string raw)
    {
        _ = id;
        var v = JsonDocument.Parse(raw).RootElement;
        var wh = Contract.GetProperty("webhooks");
        var corpo = S(wh, "body")!;
        var segredo = S(wh, "secret")!;
        var agora = DateTimeOffset.FromUnixTimeSeconds(v.GetProperty("now").GetInt64());
        var tolerancia = I(v, "tolerance") ?? 300;
        var valid = B(v, "valid")!.Value;
        Assert.Equal(NextApiWebhooks.SignatureHeader, S(wh, "header"));
        Assert.Equal(valid, NextApiWebhooks.VerificarAssinatura(corpo, S(v, "header"), segredo, tolerancia, agora));
        Assert.Equal(valid, NextApiWebhooks.VerificarAssinatura(System.Text.Encoding.UTF8.GetBytes(corpo), S(v, "header"), ["outro", segredo], tolerancia, agora));
        if (I(v, "tolerance") is null) Assert.Equal(valid, NextApiWebhooks.VerificarAssinatura(corpo, S(v, "header"), segredo, agora: agora));
    }

    private sealed class Failing : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            throw new HttpRequestException("connection refused");
        }
    }

    [Fact]
    public async Task FalhaDeRedeERepetidaEViraConnectionSemAChave()
    {
        var handler = new Failing();
        var error = await Assert.ThrowsAsync<NextApiConnectionException>(() => Client(handler, maxRetries: 1).Creditos.ConsultarAsync());
        Assert.Equal(2, handler.Calls);
        Assert.DoesNotContain(Key, error.Message);
    }

    [Fact]
    public async Task RedirecionamentoViraErro()
    {
        var fake = new Fake(() =>
        {
            var r = new HttpResponseMessage(HttpStatusCode.Found);
            r.Headers.Location = new Uri("https://evil.example/");
            return r;
        });
        await Assert.ThrowsAsync<NextApiConnectionException>(() => Client(fake).Creditos.ConsultarAsync());
        Assert.Single(fake.Seen);
    }

    private sealed class Hanging : HttpMessageHandler
    {
        public int Calls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException();
        }
    }

    [Fact]
    public async Task TempoEsgotadoViraConnection()
    {
        var error = await Assert.ThrowsAsync<NextApiConnectionException>(
            () => Client(new Hanging(), maxRetries: 0, timeout: TimeSpan.FromMilliseconds(20)).Creditos.ConsultarAsync());
        Assert.Contains("20 ms", error.Message);
    }

    [Fact]
    public async Task CancelamentoDoChamadorNaoRepete()
    {
        var handler = new Hanging();
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(20));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Client(handler).Creditos.ConsultarAsync(cts.Token));
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public void AChaveNaoAparece()
    {
        var api = Client(new Fake(() => Json("{}")));
        Assert.DoesNotContain(Key, api.ToString());
        Assert.Equal(NextApiEnvironment.Sandbox, api.Environment);
        Assert.DoesNotContain(Key, new NextApiOptions { ApiKey = Key }.ToString());
    }

    [Fact]
    public void BaseUrlExigeHttps()
    {
        Assert.Throws<ArgumentException>(() => new NextApiClient(new NextApiOptions { ApiKey = Key, BaseUrl = new Uri("http://api.nextapi.com.br") }));
        using var _ = new NextApiClient(new NextApiOptions { ApiKey = Key, BaseUrl = new Uri("http://localhost:5112") });
    }

    [Fact]
    public void SemChaveErroClaro()
    {
        var saved = Environment.GetEnvironmentVariable("NEXTAPI_KEY");
        Environment.SetEnvironmentVariable("NEXTAPI_KEY", null);
        try
        {
            Assert.Throws<NextApiAuthenticationException>(() => new NextApiClient());
            Environment.SetEnvironmentVariable("NEXTAPI_KEY", "nxa_live_abc");
            using var api = new NextApiClient();
            Assert.Equal(NextApiEnvironment.Production, api.Environment);
        }
        finally
        {
            Environment.SetEnvironmentVariable("NEXTAPI_KEY", saved);
        }
    }

    [Fact]
    public async Task CorpoDeErroQueNaoEJson()
    {
        var fake = new Fake(() => new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("<html>Bad Gateway</html>") });
        var error = await Assert.ThrowsAsync<NextApiServerException>(() => Client(fake, maxRetries: 0).Creditos.ConsultarAsync());
        Assert.Equal("HTTP 500", error.Message);
        Assert.Equal("<html>Bad Gateway</html>", error.Body);
    }

    [Fact]
    public void AddNextApiResolveOCliente()
    {
        var services = new Microsoft.Extensions.DependencyInjection.ServiceCollection();
        Sharpfy.Nextapi.Extensions.ServiceCollectionExtensions.AddNextApi(services, o => o.ApiKey = Key);
        using var provider = Microsoft.Extensions.DependencyInjection.ServiceCollectionContainerBuilderExtensions.BuildServiceProvider(services);
        var api = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<NextApiClient>(provider);
        Assert.Equal(NextApiEnvironment.Sandbox, api.Environment);
    }

    [Fact]
    public void CnpjAlfanumerico() => Assert.Equal("12ABC34501DE35", NextApiInput.NormalizeCnpj("12.abc.345/01de-35"));

    // ---- Fumaça contra a API publicada (sdks/smoke.sh): só roda com NEXTAPI_SMOKE_KEY. ----
    private static readonly string? SmokeKey = Environment.GetEnvironmentVariable("NEXTAPI_SMOKE_KEY");
    private static readonly string SmokeEnv = Environment.GetEnvironmentVariable("NEXTAPI_SMOKE_ENV") ?? "production";

    [Fact]
    public async Task Smoke()
    {
        if (string.IsNullOrEmpty(SmokeKey)) return; // sem chave, nada a fazer
        var smoke = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "smoke.json"))).RootElement;
        var failures = new List<string>();
        foreach (var step in smoke.GetProperty("steps").EnumerateArray())
        {
            if (S(step, "env") is { } env && env != SmokeEnv) continue;
            var key = B(step, "badKey") == true ? SmokeKey[..9] + "chave-invalida" : SmokeKey;
            using var api = new NextApiClient(new NextApiOptions { ApiKey = key, MaxRetries = 4 });
            string got, detail = "";
            try
            {
                await Invoke(api, S(step, "call")!, step.GetProperty("args"));
                got = "ok";
            }
            catch (NextApiConnectionException e) { got = "connection"; detail = $" ({e.Message})"; }
            catch (NextApiException e)
            {
                got = Classes.FirstOrDefault(c => c.Value == e.GetType()).Key ?? "other";
                detail = $" ({e.Status}/{e.Code} {e.Message} req={e.RequestId})";
            }
            Console.WriteLine($"SMOKE dotnet {SmokeEnv} {S(step, "id")}: {got}{detail}");
            if (!step.GetProperty("expect").EnumerateArray().Any(x => x.GetString() == got)) failures.Add($"{S(step, "id")}: {got}");
        }
        Assert.Empty(failures);
    }
}
