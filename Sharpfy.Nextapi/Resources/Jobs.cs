using System.Diagnostics;
using System.Runtime.CompilerServices;
using Sharpfy.Nextapi.Models;
using static Sharpfy.Nextapi.NextApiInput;

namespace Sharpfy.Nextapi.Resources;

/// <summary>
/// Acompanhamento dos lotes assíncronos (jobs), criados por <c>Cnpj.CriarLoteAsync</c> e <c>Cnpj.CriarLoteTempoRealAsync</c>.
/// Consultar não consome créditos. O jeito recomendado de saber do fim é o webhook <c>job.*</c>; <see cref="AguardarAsync"/>
/// é o atalho por polling.
/// </summary>
public sealed class JobsResource(NextApiClient client) : ResourceBase(client)
{
    /// <summary>Estados em que o job não muda mais. <c>pausado_*</c> não é final: o job retoma sozinho.</summary>
    public static readonly IReadOnlyList<string> EstadosFinais = ["concluido", "concluido_parcial", "falhou", "cancelado"];

    /// <summary>Jobs do workspace no ambiente da chave, do mais recente para o mais antigo.</summary>
    /// <param name="estado"><c>recebido</c>, <c>processando</c>, <c>pausado_saldo</c>, <c>pausado_bloqueio</c>, <c>concluido</c>,
    /// <c>concluido_parcial</c>, <c>falhou</c>, <c>cancelado</c>.</param>
    /// <param name="tipo"><c>cnpj.consulta</c> ou <c>cnpj.tempo_real</c>.</param>
    /// <param name="cursor"><c>ProximoCursor</c> da página anterior.</param>
    /// <param name="limite">Jobs por página (padrão 20, máximo 100).</param>
    public Task<JobListResponse> ListarAsync(string? estado = null, string? tipo = null, string? cursor = null, int? limite = null,
        CancellationToken cancellationToken = default) =>
        GetAsync<JobListResponse>("/v1/jobs" + Query(("estado", estado), ("tipo", tipo), ("cursor", cursor), ("limite", limite)), cancellationToken);

    /// <summary>Estado, contagens, custo estimado e realizado de um job.</summary>
    public Task<JobResponse> ObterAsync(string id, CancellationToken cancellationToken = default) =>
        GetAsync<JobResponse>($"/v1/jobs/{JobId(id)}", cancellationToken);

    /// <summary>Uma página de itens, em ordem de posição. Use <c>ProximoCursor</c> em <paramref name="cursor"/> enquanto <c>TemMais</c>.</summary>
    /// <param name="situacao"><c>pendente</c>, <c>processando</c>, <c>ok</c>, <c>nao_encontrado</c>, <c>invalido</c>, <c>erro</c>, <c>nao_processado</c>.</param>
    /// <param name="limite">Itens por página (padrão 100, máximo 500).</param>
    public Task<JobItensResponse> ListarItensAsync(string id, string? cursor = null, string? situacao = null, int? limite = null,
        CancellationToken cancellationToken = default) =>
        GetAsync<JobItensResponse>($"/v1/jobs/{JobId(id)}/itens" + Query(("cursor", cursor), ("situacao", situacao), ("limite", limite)),
            cancellationToken);

    /// <summary>Todos os itens, página a página, seguindo o cursor.</summary>
    /// <example><code>
    /// await foreach (var item in nextapi.Jobs.IterarItensAsync(job.Id!, situacao: "ok"))
    ///     Console.WriteLine(item.Cnpj);
    /// </code></example>
    public IAsyncEnumerable<JobItemResponse> IterarItensAsync(string id, string? situacao = null, int? limite = null,
        CancellationToken cancellationToken = default) =>
        Iterar(JobId(id), situacao, limite, cancellationToken); // id validado já na chamada, não só ao enumerar

    private async IAsyncEnumerable<JobItemResponse> Iterar(string id, string? situacao, int? limite,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        string? cursor = null;
        do
        {
            var page = await ListarItensAsync(id, cursor, situacao, limite, cancellationToken).ConfigureAwait(false);
            foreach (var item in page.Items ?? []) yield return item;
            cursor = page.TemMais == true && !string.IsNullOrEmpty(page.ProximoCursor) ? page.ProximoCursor : null;
        } while (cursor is not null);
    }

    /// <summary>
    /// O resultado completo em streaming (<c>jsonl</c>, o padrão, ou <c>csv</c>), sem carregar tudo em memória. Feche o
    /// stream ao terminar. O <c>Timeout</c> do cliente vale até a resposta começar, não para o arquivo inteiro.
    /// </summary>
    /// <example><code>
    /// await using var resultado = await nextapi.Jobs.BaixarResultadoAsync(job.Id!, formato: "csv");
    /// await using var arquivo = File.Create("resultado.csv");
    /// await resultado.CopyToAsync(arquivo);
    /// </code></example>
    public Task<Stream> BaixarResultadoAsync(string id, string? formato = null, CancellationToken cancellationToken = default) =>
        SendStreamAsync(new NextApiRequest(HttpMethod.Get, $"/v1/jobs/{JobId(id)}/resultado" + Query(("formato", formato))), cancellationToken);

    /// <summary>Cancela o que ainda não rodou; o que já foi processado continua cobrado e disponível. Não é repetido sozinho.</summary>
    public Task<JobResponse> CancelarAsync(string id, CancellationToken cancellationToken = default) =>
        SendAsync<JobResponse>(new NextApiRequest(HttpMethod.Post, $"/v1/jobs/{JobId(id)}/cancelamento"), cancellationToken);

    /// <summary>
    /// Consulta o job até um estado final (<see cref="EstadosFinais"/>), com espera crescente entre as consultas, e devolve
    /// o job. Passou do tempo-limite: <see cref="NextApiTimeoutException"/> (o job continua rodando). Para produção,
    /// prefira o webhook <c>job.*</c>.
    /// </summary>
    public Task<JobResponse> AguardarAsync(string id, AguardarJobOpcoes? opcoes = null, CancellationToken cancellationToken = default) =>
        Aguardar(JobId(id), opcoes ?? new AguardarJobOpcoes(), cancellationToken);

    private async Task<JobResponse> Aguardar(string id, AguardarJobOpcoes opcoes, CancellationToken cancellationToken)
    {
        var interval = opcoes.Intervalo < TimeSpan.Zero ? TimeSpan.Zero : opcoes.Intervalo;
        var maxInterval = opcoes.IntervaloMaximo < interval ? interval : opcoes.IntervaloMaximo;
        var forever = opcoes.Timeout == System.Threading.Timeout.InfiniteTimeSpan;
        var clock = Stopwatch.StartNew();
        var wait = interval;
        while (true)
        {
            var job = await ObterAsync(id, cancellationToken).ConfigureAwait(false);
            opcoes.AoAtualizar?.Invoke(job);
            if (job.Estado is { } estado && EstadosFinais.Contains(estado)) return job;
            var left = forever ? TimeSpan.MaxValue : opcoes.Timeout - clock.Elapsed;
            if (left <= TimeSpan.Zero)
                throw new NextApiTimeoutException(
                    $"O job {id} não terminou em {opcoes.Timeout.TotalMilliseconds:0} ms (estado {job.Estado ?? "desconhecido"}). Ele continua rodando na API.",
                    job);
            await Task.Delay(wait < left ? wait : left, cancellationToken).ConfigureAwait(false);
            var next = TimeSpan.FromTicks(Math.Max(TimeSpan.TicksPerMillisecond, (long)Math.Ceiling(wait.Ticks * 1.5)));
            wait = next > maxInterval ? maxInterval : next;
        }
    }
}

/// <summary>Opções de <see cref="JobsResource.AguardarAsync"/>.</summary>
public sealed record AguardarJobOpcoes
{
    /// <summary>Espera depois da primeira consulta e base do crescimento (×1,5 a cada consulta). Padrão 2 s.</summary>
    public TimeSpan Intervalo { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>Teto da espera entre consultas. Padrão 30 s.</summary>
    public TimeSpan IntervaloMaximo { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Desiste depois disso, com <see cref="NextApiTimeoutException"/> (o job continua na API). Padrão 30 minutos;
    /// <see cref="System.Threading.Timeout.InfiniteTimeSpan"/> espera sem limite.
    /// </summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromMinutes(30);

    /// <summary>Chamado a cada consulta, com o job atualizado (para mostrar progresso).</summary>
    public Action<JobResponse>? AoAtualizar { get; init; }
}
