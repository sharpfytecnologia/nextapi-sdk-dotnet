using System.Net.Http.Headers;
using System.Text;
using Sharpfy.Nextapi.Models;
using static Sharpfy.Nextapi.NextApiInput;

namespace Sharpfy.Nextapi.Resources;

public abstract class ResourceBase(NextApiClient client)
{
    private protected Task<T> SendAsync<T>(NextApiRequest call, CancellationToken ct) => client.SendAsync<T>(call, ct);
    private protected Task<Stream> SendStreamAsync(NextApiRequest call, CancellationToken ct) => client.SendStreamAsync(call, ct);
    protected Task<T> GetAsync<T>(string path, CancellationToken ct) => client.SendAsync<T>(HttpMethod.Get, path, null, ct);
    protected Task<T> PostAsync<T>(string path, object body, CancellationToken ct) => client.SendAsync<T>(HttpMethod.Post, path, body, ct);
    protected Task DeleteAsync(string path, CancellationToken ct) => client.SendAsync<object?>(HttpMethod.Delete, path, null, ct);
}

/// <summary>Consultas por CNPJ, com ou sem pontuação, numérico ou alfanumérico.</summary>
public sealed class CnpjResource(NextApiClient client) : ResourceBase(client)
{
    /// <summary>Dados cadastrais do estabelecimento (1 crédito).</summary>
    /// <param name="toleranceDays">Idade máxima aceita do dado em cache, em dias (0 a 45). 0 força tempo real.</param>
    public Task<CnpjItemResponse> ConsultarAsync(string cnpj, int? toleranceDays = null, CancellationToken cancellationToken = default) =>
        GetAsync<CnpjItemResponse>($"/v1/cnpj/{NormalizeCnpj(cnpj)}" + Query(("toleranceDays", toleranceDays)), cancellationToken);

    /// <summary>Consulta em tempo real ao provedor (<c>toleranceDays = 0</c>); exige plano que permita.</summary>
    public Task<CnpjItemResponse> ConsultarAoVivoAsync(string cnpj, CancellationToken cancellationToken = default) =>
        ConsultarAsync(cnpj, 0, cancellationToken);

    /// <summary>Situação no Simples Nacional e no MEI.</summary>
    public Task<CnpjSimplesResponse> ObterSimplesAsync(string cnpj, int? toleranceDays = null, CancellationToken cancellationToken = default) =>
        GetAsync<CnpjSimplesResponse>($"/v1/cnpj/{NormalizeCnpj(cnpj)}/simples" + Query(("toleranceDays", toleranceDays)), cancellationToken);

    /// <summary>Inscrições estaduais do estabelecimento, uma por UF.</summary>
    public Task<IReadOnlyList<CnpjInscricaoEstadualResponse>> ObterInscricoesEstaduaisAsync(string cnpj, CancellationToken cancellationToken = default) =>
        GetAsync<IReadOnlyList<CnpjInscricaoEstadualResponse>>($"/v1/cnpj/{NormalizeCnpj(cnpj)}/ie", cancellationToken);

    /// <summary>Sanções (CEIS, CNEP, CEPIM) e dívida ativa da União. Planos pagos ou créditos avulsos.</summary>
    public Task<CnpjConformidadeResponse> ObterConformidadeAsync(string cnpj, CancellationToken cancellationToken = default) =>
        GetAsync<CnpjConformidadeResponse>($"/v1/cnpj/{NormalizeCnpj(cnpj)}/conformidade", cancellationToken);

    /// <summary>Sócios e empresas ligadas pelos mesmos sócios (grupo econômico), paginado.</summary>
    public Task<CnpjRelacionamentoResponse> ObterRelacionamentosAsync(string cnpj, int? page = null, int? pageSize = null,
        bool? incluirInativas = null, CancellationToken cancellationToken = default) =>
        GetAsync<CnpjRelacionamentoResponse>($"/v1/cnpj/{NormalizeCnpj(cnpj)}/relacionamentos"
            + Query(("page", page), ("pageSize", pageSize), ("incluirInativas", incluirInativas)), cancellationToken);

    /// <summary>Até 100 CNPJs numa chamada; 1 crédito por CNPJ encontrado. Nunca repetida automaticamente.</summary>
    public Task<IReadOnlyList<CnpjItemResponse>> ConsultarLoteAsync(IEnumerable<string> cnpjs, CancellationToken cancellationToken = default) =>
        PostAsync<IReadOnlyList<CnpjItemResponse>>("/v1/cnpj/batch", new { cnpjs = Batch(cnpjs) }, cancellationToken);

    /// <summary>Simples Nacional de até 100 CNPJs numa chamada. Nunca repetida automaticamente.</summary>
    public Task<IReadOnlyList<CnpjSimplesResponse>> ObterSimplesLoteAsync(IEnumerable<string> cnpjs, CancellationToken cancellationToken = default) =>
        PostAsync<IReadOnlyList<CnpjSimplesResponse>>("/v1/cnpj/batch/simples", new { cnpjs = Batch(cnpjs) }, cancellationToken);

    private const string Lotes = "/v1/cnpj/lotes";
    private const string LotesTempoReal = "/v1/cnpj/lotes/tempo-real";

    /// <summary>
    /// Lote assíncrono na base local: até 10.000 CNPJs, processados em segundo plano. Responde na hora com o job
    /// (<c>Estado = "recebido"</c>); acompanhe com <c>Jobs.ObterAsync</c>/<c>Jobs.AguardarAsync</c> ou pelo webhook
    /// <c>job.*</c>. 1 crédito por CNPJ encontrado. CNPJ inválido vira item <c>invalido</c>, sem derrubar o job. Só é
    /// repetido sozinho com Idempotency-Key.
    /// </summary>
    public Task<JobResponse> CriarLoteAsync(IEnumerable<string> cnpjs, CriarLoteOpcoes? opcoes = null, CancellationToken cancellationToken = default) =>
        CriarAsync(Lotes, Json(AsyncBatch(cnpjs), opcoes, null), opcoes, cancellationToken);

    /// <summary>
    /// Lote assíncrono em tempo real: cada CNPJ é a consulta em tempo real (até 500 por job), ao preço dela. Com
    /// <c>ToleranceDays</c>, dado local mais novo que isso sai da base, a 1 crédito.
    /// </summary>
    public Task<JobResponse> CriarLoteTempoRealAsync(IEnumerable<string> cnpjs, CriarLoteTempoRealOpcoes? opcoes = null,
        CancellationToken cancellationToken = default) =>
        CriarAsync(LotesTempoReal, Json(AsyncBatch(cnpjs), opcoes, opcoes?.ToleranceDays), opcoes, cancellationToken);

    /// <summary>Como <see cref="CriarLoteAsync"/>, com os CNPJs num CSV de uma coluna (cabeçalho opcional, até 5 MB), enviado em multipart.</summary>
    /// <param name="csv">Conteúdo do CSV (não o caminho: para um arquivo, use a sobrecarga com <see cref="Stream"/>).</param>
    public Task<JobResponse> CriarLoteCsvAsync(string csv, CriarLoteOpcoes? opcoes = null, CancellationToken cancellationToken = default) =>
        CriarLoteCsvAsync(Encoding.UTF8.GetBytes(csv ?? ""), opcoes, cancellationToken);

    /// <inheritdoc cref="CriarLoteCsvAsync(string, CriarLoteOpcoes?, CancellationToken)"/>
    public Task<JobResponse> CriarLoteCsvAsync(byte[] csv, CriarLoteOpcoes? opcoes = null, CancellationToken cancellationToken = default) =>
        CriarAsync(Lotes, Csv(csv, opcoes, null), opcoes, cancellationToken);

    /// <summary>Como <see cref="CriarLoteAsync"/>, com o CSV lido de um stream (ex.: <c>File.OpenRead("cnpjs.csv")</c>).</summary>
    public async Task<JobResponse> CriarLoteCsvAsync(Stream csv, CriarLoteOpcoes? opcoes = null, CancellationToken cancellationToken = default) =>
        await CriarLoteCsvAsync(await ReadAllAsync(csv, cancellationToken).ConfigureAwait(false), opcoes, cancellationToken).ConfigureAwait(false);

    /// <summary>Como <see cref="CriarLoteTempoRealAsync"/>, com os CNPJs num CSV de uma coluna, enviado em multipart.</summary>
    /// <param name="csv">Conteúdo do CSV (não o caminho: para um arquivo, use a sobrecarga com <see cref="Stream"/>).</param>
    public Task<JobResponse> CriarLoteTempoRealCsvAsync(string csv, CriarLoteTempoRealOpcoes? opcoes = null, CancellationToken cancellationToken = default) =>
        CriarLoteTempoRealCsvAsync(Encoding.UTF8.GetBytes(csv ?? ""), opcoes, cancellationToken);

    /// <inheritdoc cref="CriarLoteTempoRealCsvAsync(string, CriarLoteTempoRealOpcoes?, CancellationToken)"/>
    public Task<JobResponse> CriarLoteTempoRealCsvAsync(byte[] csv, CriarLoteTempoRealOpcoes? opcoes = null, CancellationToken cancellationToken = default) =>
        CriarAsync(LotesTempoReal, Csv(csv, opcoes, opcoes?.ToleranceDays), opcoes, cancellationToken);

    /// <summary>Como <see cref="CriarLoteTempoRealAsync"/>, com o CSV lido de um stream.</summary>
    public async Task<JobResponse> CriarLoteTempoRealCsvAsync(Stream csv, CriarLoteTempoRealOpcoes? opcoes = null, CancellationToken cancellationToken = default) =>
        await CriarLoteTempoRealCsvAsync(await ReadAllAsync(csv, cancellationToken).ConfigureAwait(false), opcoes, cancellationToken).ConfigureAwait(false);

    private Task<JobResponse> CriarAsync(string path, NextApiRequest call, CriarLoteOpcoes? opcoes, CancellationToken ct)
    {
        var key = opcoes?.IdempotencyKey ?? (opcoes?.GerarIdempotencyKey == true ? NovaIdempotencyKey() : null);
        return SendAsync<JobResponse>(call with { Path = path, IdempotencyKey = key, Retry = key is not null }, ct);
    }

    private static NextApiRequest Json(List<string> cnpjs, CriarLoteOpcoes? opcoes, int? toleranceDays)
    {
        var body = new Dictionary<string, object> { ["cnpjs"] = cnpjs };
        if (opcoes?.Referencia is { } referencia) body["referencia"] = referencia;
        if (opcoes?.PermitirParcial is { } parcial) body["permitirParcial"] = parcial;
        if (toleranceDays is { } dias) body["toleranceDays"] = dias;
        return new NextApiRequest(HttpMethod.Post, "") { Body = body };
    }

    private static NextApiRequest Csv(byte[] csv, CriarLoteOpcoes? opcoes, int? toleranceDays)
    {
        ArgumentNullException.ThrowIfNull(csv);
        // O conteúdo é descartado com a requisição: cada tentativa monta o seu.
        return new NextApiRequest(HttpMethod.Post, "")
        {
            Form = () =>
            {
                var boundary = "nextapi-" + Guid.NewGuid().ToString("N");
                var form = new MultipartFormDataContent(boundary);
                // Sem aspas no boundary, como os outros clientes HTTP mandam.
                form.Headers.ContentType = MediaTypeHeaderValue.Parse($"multipart/form-data; boundary={boundary}");
                var file = new ByteArrayContent(csv);
                file.Headers.ContentDisposition = new ContentDispositionHeaderValue("form-data") { Name = "\"arquivo\"", FileName = "\"cnpjs.csv\"" };
                file.Headers.ContentType = new MediaTypeHeaderValue("text/csv");
                form.Add(file);
                if (opcoes?.Referencia is { } referencia) form.Add(Field("referencia", referencia));
                if (opcoes?.PermitirParcial is { } parcial) form.Add(Field("permitirParcial", parcial ? "true" : "false"));
                if (toleranceDays is { } dias) form.Add(Field("toleranceDays", dias.ToString(System.Globalization.CultureInfo.InvariantCulture)));
                return form;
            },
        };
    }

    private static ByteArrayContent Field(string name, string value)
    {
        var part = new ByteArrayContent(Encoding.UTF8.GetBytes(value));
        part.Headers.ContentDisposition = new ContentDispositionHeaderValue("form-data") { Name = $"\"{name}\"" };
        return part;
    }

    private static async Task<byte[]> ReadAllAsync(Stream stream, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, ct).ConfigureAwait(false);
        return buffer.ToArray();
    }
}

/// <summary>Opções da criação de lote assíncrono. Só vai na requisição o que foi informado.</summary>
public record CriarLoteOpcoes
{
    /// <summary>Texto livre seu (até 100 caracteres), devolvido no job e nos webhooks: o id do pedido, da planilha...</summary>
    public string? Referencia { get; init; }

    /// <summary>
    /// Roda até onde o saldo der, em vez de recusar o lote (402, erro 1031) quando o saldo não cobre a estimativa. Se o
    /// saldo acabar no meio, o job pausa (<c>pausado_saldo</c>) e retoma sozinho quando houver crédito.
    /// </summary>
    public bool? PermitirParcial { get; init; }

    /// <summary>
    /// Idempotency-Key: repetir a criação com a mesma chave em 24 horas devolve o mesmo job, sem cobrar de novo. Com ela
    /// (ou com <see cref="GerarIdempotencyKey"/>), o SDK também repete a criação sozinho em falha transitória; sem ela, nunca.
    /// </summary>
    public string? IdempotencyKey { get; init; }

    /// <summary>Gera uma Idempotency-Key nova (UUID) para esta chamada, usada em todas as tentativas.</summary>
    public bool GerarIdempotencyKey { get; init; }
}

/// <summary>Opções do lote assíncrono em tempo real.</summary>
public sealed record CriarLoteTempoRealOpcoes : CriarLoteOpcoes
{
    /// <summary>Dado local mais novo que isso (0 a 45 dias) sai da base, a 1 crédito; o resto vai em tempo real. Padrão 0.</summary>
    public int? ToleranceDays { get; init; }
}

public sealed class SociosResource(NextApiClient client) : ResourceBase(client)
{
    /// <summary>
    /// Empresas do sócio. O hash vem de <c>ObterRelacionamentosAsync</c> (<c>Socios[].HashSocio</c>); com
    /// <c>VinculoVerificavel</c> falso ele é provisório: não guarde.
    /// </summary>
    public Task<SocioEmpresasResponse> ListarEmpresasAsync(string hashSocio, int? page = null, int? pageSize = null,
        bool? incluirInativas = null, CancellationToken cancellationToken = default) =>
        GetAsync<SocioEmpresasResponse>($"/v1/socios/{HashSocio(hashSocio)}/empresas"
            + Query(("page", page), ("pageSize", pageSize), ("incluirInativas", incluirInativas)), cancellationToken);
}

/// <summary>Filtros de <see cref="CepsResource.BuscarAsync"/>. <c>Q</c> (texto livre) não combina com <c>Logradouro</c>.</summary>
public sealed record CepFiltro
{
    public string? Uf { get; init; }
    public int? IdMunicipio { get; init; }
    public string? NomeMunicipio { get; init; }
    public string? Logradouro { get; init; }
    public string? Q { get; init; }
    public int? Page { get; init; }
    public int? PageSize { get; init; }
}

public sealed class CepsResource(NextApiClient client) : ResourceBase(client)
{
    /// <summary>Endereço e coordenadas de um CEP.</summary>
    public Task<CepItemResponse> ConsultarAsync(string cep, CancellationToken cancellationToken = default) =>
        GetAsync<CepItemResponse>($"/v1/ceps/{NormalizeCep(cep)}", cancellationToken);

    /// <summary>Busca por UF, município, logradouro ou texto livre.</summary>
    public Task<Page<CepItemResponse>> BuscarAsync(CepFiltro filtro, CancellationToken cancellationToken = default) =>
        GetAsync<Page<CepItemResponse>>("/v1/ceps" + Query(("uf", filtro.Uf), ("idMunicipio", filtro.IdMunicipio),
            ("nomeMunicipio", filtro.NomeMunicipio), ("logradouro", filtro.Logradouro), ("q", filtro.Q),
            ("page", filtro.Page), ("pageSize", filtro.PageSize)), cancellationToken);

    /// <summary>CEPs num raio (em metros) ao redor de uma coordenada.</summary>
    public Task<Page<CepItemResponse>> BuscarProximosAsync(double latitude, double longitude, double raioMetro, int? page = null,
        int? pageSize = null, CancellationToken cancellationToken = default)
    {
        RequireRange(latitude, -90, 90, "latitude");
        RequireRange(longitude, -180, 180, "longitude");
        RequirePositive(raioMetro, "raioMetro");
        return GetAsync<Page<CepItemResponse>>("/v1/ceps/geo" + Query(("latitude", latitude), ("longitude", longitude),
            ("raioMetro", raioMetro), ("page", page), ("pageSize", pageSize)), cancellationToken);
    }

    /// <summary>CEPs num raio (em metros) ao redor de outro CEP.</summary>
    public Task<Page<CepItemResponse>> BuscarProximosDoCepAsync(string cep, double raioMetro, int? page = null, int? pageSize = null,
        CancellationToken cancellationToken = default)
    {
        var value = NormalizeCep(cep);
        RequirePositive(raioMetro, "raioMetro");
        return GetAsync<Page<CepItemResponse>>($"/v1/ceps/geo/{value}" + Query(("raioMetro", raioMetro), ("page", page),
            ("pageSize", pageSize)), cancellationToken);
    }
}

/// <summary>Filtros de <see cref="EmpresasResource.PesquisarAsync"/>. <c>Ceps</c> e <c>Cnaes</c> aceitam vários valores separados por vírgula.</summary>
public sealed record EmpresaFiltro
{
    public string? Q { get; init; }
    public string? Uf { get; init; }
    public string? CodigoMunicipio { get; init; }
    public string? CnpjRaiz { get; init; }
    public string? Cnpj { get; init; }
    public DateOnly? DataAberturaInicio { get; init; }
    public DateOnly? DataAberturaFim { get; init; }
    public string? CodigoSituacaoCadastral { get; init; }
    public string? Ceps { get; init; }
    public string? Cnaes { get; init; }
    public int? Page { get; init; }
    public int? PageSize { get; init; }
}

public sealed class EmpresasResource(NextApiClient client) : ResourceBase(client)
{
    public Task<Page<CnpjSimplifiedResponse>> PesquisarAsync(EmpresaFiltro filtro, CancellationToken cancellationToken = default) =>
        GetAsync<Page<CnpjSimplifiedResponse>>("/v1/empresas" + Query(("q", filtro.Q), ("uf", filtro.Uf),
            ("codigoMunicipio", filtro.CodigoMunicipio), ("cnpjRaiz", filtro.CnpjRaiz), ("cnpj", filtro.Cnpj),
            ("dataAberturaInicio", filtro.DataAberturaInicio), ("dataAberturaFim", filtro.DataAberturaFim),
            ("codigoSituacaoCadastral", filtro.CodigoSituacaoCadastral), ("ceps", filtro.Ceps), ("cnaes", filtro.Cnaes),
            ("page", filtro.Page), ("pageSize", filtro.PageSize)), cancellationToken);
}

public sealed class CnaesResource(NextApiClient client) : ResourceBase(client)
{
    public Task<Page<CnaeItemResponse>> ListarAsync(int? page = null, int? pageSize = null, CancellationToken cancellationToken = default) =>
        GetAsync<Page<CnaeItemResponse>>("/v1/cnaes" + Query(("page", page), ("pageSize", pageSize)), cancellationToken);
}

public sealed class EstadosResource(NextApiClient client) : ResourceBase(client)
{
    public Task<Page<EstadoItemResponse>> ListarAsync(int? page = null, int? pageSize = null, CancellationToken cancellationToken = default) =>
        GetAsync<Page<EstadoItemResponse>>("/v1/estados" + Query(("page", page), ("pageSize", pageSize)), cancellationToken);
}

public sealed class MunicipiosResource(NextApiClient client) : ResourceBase(client)
{
    public Task<Page<MunicipioItemResponse>> ListarAsync(string? uf = null, int? page = null, int? pageSize = null,
        CancellationToken cancellationToken = default) =>
        GetAsync<Page<MunicipioItemResponse>>("/v1/municipios" + Query(("uf", uf), ("page", page), ("pageSize", pageSize)), cancellationToken);

    /// <summary>Município pelo código da Receita (o <c>Id</c> de <c>ListarAsync</c>), com a hierarquia do IBGE.</summary>
    public Task<MunicipioDetalhadoResponse> ObterPorIdAsync(int id, CancellationToken cancellationToken = default) =>
        GetAsync<MunicipioDetalhadoResponse>($"/v1/municipios/{PositiveInt(id, "id")}", cancellationToken);
}

/// <summary>Dados de mercado agregados. Planos pagos ou créditos avulsos.</summary>
public sealed class MercadoResource(NextApiClient client) : ResourceBase(client)
{
    /// <summary>Empresas ativas, aberturas e baixas de um CNAE (com ou sem pontuação), no Brasil ou numa UF.</summary>
    public Task<MercadoCnaeResponse> ObterCnaeAsync(string cnae, string? uf = null, int? meses = null, CancellationToken cancellationToken = default)
    {
        var codigo = PathSegment(System.Text.RegularExpressions.Regex.Replace(cnae ?? "", @"[\s./-]", ""), "cnae");
        return GetAsync<MercadoCnaeResponse>($"/v1/mercado/cnaes/{codigo}" + Query(("uf", uf), ("meses", meses)), cancellationToken);
    }

    /// <summary>Empresas e economia (PIB, população) de um município, pelo código da Receita.</summary>
    public Task<MercadoMunicipioResponse> ObterMunicipioAsync(int id, CancellationToken cancellationToken = default) =>
        GetAsync<MercadoMunicipioResponse>($"/v1/mercado/municipios/{PositiveInt(id, "id")}", cancellationToken);

    /// <summary>Série de um indicador econômico (ex.: <c>ipca</c>), de <paramref name="inicio"/> a <paramref name="fim"/> (<c>AAAAMM</c>).</summary>
    public Task<MercadoIndicadorResponse> ObterIndicadorAsync(string tipo, string? inicio = null, string? fim = null,
        CancellationToken cancellationToken = default) =>
        GetAsync<MercadoIndicadorResponse>($"/v1/mercado/indicadores/{PathSegment(tipo, "tipo")}" + Query(("inicio", inicio), ("fim", fim)), cancellationToken);
}

public sealed class CreditosResource(NextApiClient client) : ResourceBase(client)
{
    /// <summary>Saldo de créditos do plano e avulsos, e os limites da chave. Não consome crédito.</summary>
    public Task<WorkspaceCreditsResponse> ConsultarAsync(CancellationToken cancellationToken = default) =>
        GetAsync<WorkspaceCreditsResponse>("/v1/credits", cancellationToken);
}

/// <summary>
/// Monitoramento de empresas: a carteira de CNPJs acompanhados e os eventos de mudança deles. Cada CNPJ custa créditos por
/// mês, debitados na inclusão; a chave de teste (<c>nxa_test_</c>) não debita.
/// </summary>
public sealed class MonitoramentosResource(NextApiClient client) : ResourceBase(client)
{
    /// <summary>
    /// Inclui até 100 CNPJs na carteira; o resultado vem CNPJ a CNPJ. Sem saldo para todos, lança
    /// <see cref="NextApiInsufficientCreditsException"/> e não inclui nenhum. Nunca é repetida sozinha (debita créditos).
    /// </summary>
    /// <param name="eventos">Tipos de evento (<c>cadastro.alterado</c>, <c>socios.alterado</c>). Nulo: todos.</param>
    /// <param name="cadencia"><c>mensal</c> (padrão).</param>
    /// <param name="canais">Avisos além do polling: <c>email</c> e/ou <c>webhook</c>. Nulo: nenhum.</param>
    public Task<MonitoramentoInscricaoResponse> IncluirAsync(IEnumerable<string> cnpjs, IEnumerable<string>? eventos = null,
        string? cadencia = null, IEnumerable<string>? canais = null, CancellationToken cancellationToken = default)
    {
        var body = new Dictionary<string, object> { ["cnpjs"] = Batch(cnpjs) };
        if (eventos is not null) body["eventos"] = eventos.ToList();
        if (cadencia is not null) body["cadencia"] = cadencia;
        if (canais is not null) body["canais"] = canais.ToList();
        return PostAsync<MonitoramentoInscricaoResponse>("/v1/monitoramentos", body, cancellationToken);
    }

    /// <summary>CNPJs ativos na carteira, em ordem de CNPJ, paginados.</summary>
    public Task<Page<MonitoramentoItemResponse>> ListarAsync(int? page = null, int? pageSize = null, CancellationToken cancellationToken = default) =>
        GetAsync<Page<MonitoramentoItemResponse>>("/v1/monitoramentos" + Query(("page", page), ("pageSize", pageSize)), cancellationToken);

    /// <summary>Tira o CNPJ da carteira. Os eventos já observados continuam no polling.</summary>
    public Task RemoverAsync(string cnpj, CancellationToken cancellationToken = default) =>
        DeleteAsync($"/v1/monitoramentos/{NormalizeCnpj(cnpj)}", cancellationToken);

    /// <summary>
    /// Eventos da carteira, em ordem. Guarde <c>ProximoCursor</c> e envie em <paramref name="cursor"/> na chamada seguinte.
    /// Entrega pelo menos uma vez: deduplique pelo <c>Id</c>.
    /// </summary>
    /// <param name="tipo">Tipos de evento separados por vírgula.</param>
    /// <param name="desde">Só eventos observados a partir deste instante (ISO 8601, UTC).</param>
    /// <param name="limite">Eventos por página (padrão e máximo 100).</param>
    public Task<MonitoramentoEventosResponse> ListarEventosAsync(string? cursor = null, string? tipo = null, string? desde = null,
        int? limite = null, CancellationToken cancellationToken = default) =>
        GetAsync<MonitoramentoEventosResponse>("/v1/monitoramentos/eventos"
            + Query(("cursor", cursor), ("tipo", tipo), ("desde", desde), ("limite", limite)), cancellationToken);
}
