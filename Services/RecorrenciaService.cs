using Google.Cloud.Firestore;
using Grpc.Core;
using ProjetoISP.Baldan.Models.Checklist;
using ProjetoISP.Baldan.Models.Inspecoes;
using ProjetoISP.Baldan.Models.Setores;

namespace ProjetoISP.Baldan.Services
{
    /// <summary>Quanto uma pergunta já foi usada e se ela dispara o aviso de "não aplicável" repetido.</summary>
    public record UsoPergunta(int TotalRespostas, bool AvisoNaoAplicavel);

    /// <summary>Uma não conformidade reincidente: mesma pergunta reprovada em inspeções seguidas no mesmo setor.</summary>
    public record Reincidencia(
        string IdSetor, string NomeSetor, string IdItemChecklist, string Pergunta,
        int OcorrenciasSeguidas, DateTime UltimaOcorrencia);

    /// <summary>
    /// Regras de recorrência (única fonte da verdade): aviso de "não aplicável" repetido
    /// e não conformidades reincidentes. O painel e a tela de checklist usam este serviço.
    /// </summary>
    public class RecorrenciaService
    {
        // Vira true se o Firestore reclamar que falta o índice da consulta "últimas respostas da pergunta".
        // A partir daí usamos o caminho antigo (mais caro, mas que não precisa de índice).
        private static volatile bool _semIndiceUso;

        private readonly FirestoreDb _db;
        private readonly FirestoreCacheService _cache;
        private readonly ILogger<RecorrenciaService> _logger;

        /// <summary>Quantos checklists seguidos "não aplicável" geram o aviso (padrão 10).</summary>
        public int UltimosChecklists { get; }

        public RecorrenciaService(
            FirestoreDb db, FirestoreCacheService cache, IConfiguration configuracao, ILogger<RecorrenciaService> logger)
        {
            _db = db;
            _cache = cache;
            _logger = logger;

            // Opcional, no appsettings.json: "Recorrencia": { "UltimosChecklistsNaoAplicavel": 10 }
            var configurado = configuracao.GetValue<int?>("Recorrencia:UltimosChecklistsNaoAplicavel");
            UltimosChecklists = configurado is > 0 ? configurado.Value : 10;
        }

        // ------------------------------------------------------------------
        // Aviso laranja: pergunta "não aplicável" nos últimos N checklists
        //
        // Antes: cada abertura do painel / da tela Perguntas lia TODAS as respostas de TODAS as perguntas.
        // Agora: o resultado de todas as perguntas é calculado de uma vez, guardado em cache (15 min por padrão)
        // e, por pergunta, lê só a contagem + as últimas N respostas.
        // ------------------------------------------------------------------
        public async Task<Dictionary<string, UsoPergunta>> AnalisarPerguntasAsync(IEnumerable<string> idsItens)
        {
            var todos = await _cache.ObterOuCriarAsync(
                "fs_cache:usoPerguntas", _cache.TtlUsoPerguntas, Array.Empty<string>(), CalcularUsoDeTodasAsync);

            // Pergunta criada depois do último cálculo ainda não tem respostas.
            return idsItens
                .Distinct()
                .ToDictionary(id => id, id => todos.TryGetValue(id, out var uso) ? uso : new UsoPergunta(0, false));
        }

        private async Task<Dictionary<string, UsoPergunta>> CalcularUsoDeTodasAsync()
        {
            var itens = await _cache.ObterItensChecklistAsync();
            var ids = itens.Where(i => !string.IsNullOrEmpty(i.Id)).Select(i => i.Id!).Distinct().ToList();

            var resultados = new System.Collections.Concurrent.ConcurrentDictionary<string, UsoPergunta>();
            using var limite = new SemaphoreSlim(8);   // no máximo 8 consultas ao mesmo tempo

            await Task.WhenAll(ids.Select(async id =>
            {
                await limite.WaitAsync();
                try { resultados[id] = await AnalisarUmaPerguntaAsync(id); }
                finally { limite.Release(); }
            }));

            return new Dictionary<string, UsoPergunta>(resultados);
        }

        private async Task<UsoPergunta> AnalisarUmaPerguntaAsync(string idItem)
        {
            Query respostasDaPergunta = _db.Collection(Colecoes.ResultadosInspecao)
                .WhereEqualTo(nameof(ResultadoInspecao.IdItemChecklist), idItem);

            if (!_semIndiceUso)
            {
                try
                {
                    // Contagem agregada: custa ~1 leitura a cada 1.000 respostas, em vez de 1 por resposta.
                    var total = (int)((await respostasDaPergunta.Count().GetSnapshotAsync()).Count ?? 0);

                    // Sem respostas suficientes, o aviso é impossível: não precisa ler nada.
                    if (total < UltimosChecklists)
                        return new UsoPergunta(total, false);

                    // Exige o índice composto: IdItemChecklist (crescente) + DataRegistro (decrescente).
                    var ultimas = (await respostasDaPergunta
                            .OrderByDescending(nameof(ResultadoInspecao.DataRegistro))
                            .Limit(UltimosChecklists)
                            .GetSnapshotAsync()).Documents
                        .Select(d => d.ConvertTo<ResultadoInspecao>())
                        .ToList();

                    return new UsoPergunta(total, TodasNaoAplicaveis(ultimas));
                }
                catch (RpcException ex) when (ex.StatusCode == StatusCode.FailedPrecondition)
                {
                    _semIndiceUso = true;
                    _logger.LogWarning(ex,
                        "Falta o índice composto de resultadosInspecao (IdItemChecklist + DataRegistro desc). " +
                        "Crie-o pelo link da mensagem de erro para reduzir as leituras do Firestore. " +
                        "Enquanto isso, o aviso de \"não aplicável\" usa a leitura completa.");
                }
            }

            // Caminho antigo (sem índice): lê todas as respostas da pergunta.
            var snapshot = await respostasDaPergunta.GetSnapshotAsync();
            var respostas = snapshot.Documents.Select(d => d.ConvertTo<ResultadoInspecao>()).ToList();
            var maisRecentes = respostas
                .OrderByDescending(r => r.DataRegistro.ToDateTime())
                .Take(UltimosChecklists)
                .ToList();

            return new UsoPergunta(respostas.Count, TodasNaoAplicaveis(maisRecentes));
        }

        private bool TodasNaoAplicaveis(List<ResultadoInspecao> ultimas) =>
            ultimas.Count == UltimosChecklists && ultimas.All(r => r.RespostaColetada == RespostasPadrao.NaoAplicavel);

        // ------------------------------------------------------------------
        // Não conformidades reincidentes
        //
        // REGRA ADOTADA: uma pergunta é reincidente em um setor quando foi respondida
        // "Não conforme" em duas ou mais inspeções SEGUIDAS daquele setor (mesmo checklist).
        // A data considerada é a da última inspeção da sequência.
        // Só inspeções FINALIZADAS entram na conta (em andamento ou canceladas não contam).
        // Para mudar a regra, altere só este método.
        //
        // As inspeções finalizadas e as respostas "Não conforme" vêm do cache (3 min por padrão); os filtros
        // de período e de setor são feitos em memória, então mexer nos filtros do painel não lê o Firestore.
        // ------------------------------------------------------------------
        public async Task<List<Reincidencia>> ListarReincidenciasAsync(DateTime? deUtc, DateTime? ateUtc, string? idSetor)
        {
            var finalizadas = await _cache.ObterInspecoesFinalizadasAsync();
            var inspecoes = finalizadas
                .Where(i => !string.IsNullOrEmpty(i.Id))
                .Where(i => string.IsNullOrEmpty(idSetor) || i.IdSetor == idSetor)
                .Select(i => (Id: i.Id!, Dados: i))
                .ToList();

            if (inspecoes.Count == 0) return new List<Reincidencia>();

            var idsInspecoes = inspecoes.Select(i => i.Id).ToHashSet();

            // Só as respostas "Não conforme" interessam: a inspeção anterior é achada pela ordem das datas.
            var naoConformesLista = await _cache.ObterNaoConformesAsync();

            var naoConformes = new Dictionary<string, Dictionary<string, ResultadoInspecao>>();
            foreach (var resultado in naoConformesLista)
            {
                if (!idsInspecoes.Contains(resultado.IdInspecao)) continue;

                if (!naoConformes.TryGetValue(resultado.IdInspecao, out var porItem))
                    naoConformes[resultado.IdInspecao] = porItem = new Dictionary<string, ResultadoInspecao>();

                porItem[resultado.IdItemChecklist] = resultado;
            }

            var achados = DetectarSequencias(inspecoes, naoConformes);

            // Filtro de período (pela data da última ocorrência)
            var filtrados = achados
                .Where(a => (deUtc == null || a.Value.Data >= deUtc) && (ateUtc == null || a.Value.Data < ateUtc))
                .ToList();
            if (filtrados.Count == 0) return new List<Reincidencia>();

            var setores = await _cache.ObterSetoresAsync();
            var nomesSetores = setores.ToDictionary(s => s.Id!, s => s.Nome);

            // Texto da pergunta: o gravado na resposta; se faltar, o texto atual da pergunta
            Dictionary<string, string>? textosAtuais = null;
            if (filtrados.Any(a => string.IsNullOrEmpty(a.Value.Pergunta)))
            {
                var itens = await _cache.ObterItensChecklistAsync();
                textosAtuais = itens.ToDictionary(i => i.Id!, i => i.DescricaoPergunta);
            }

            return filtrados
                .Select(a =>
                {
                    var pergunta = !string.IsNullOrEmpty(a.Value.Pergunta)
                        ? a.Value.Pergunta
                        : (textosAtuais != null && textosAtuais.TryGetValue(a.Key.Item, out var texto) ? texto : "(pergunta removida)");

                    return new Reincidencia(
                        a.Key.Setor,
                        nomesSetores.TryGetValue(a.Key.Setor, out var nome) ? nome : "(setor removido)",
                        a.Key.Item,
                        pergunta,
                        a.Value.Seguidas,
                        a.Value.Data);
                })
                .OrderByDescending(r => r.OcorrenciasSeguidas)
                .ThenByDescending(r => r.UltimaOcorrencia)
                .ToList();
        }

        /// <summary>
        /// Núcleo da regra de reincidência. Para cada setor + checklist, percorre as inspeções em ordem de data
        /// e conta quantas vezes SEGUIDAS cada pergunta foi "Não conforme". Guarda, por setor + pergunta,
        /// a sequência mais recente com 2 ou mais ocorrências.
        /// </summary>
        public static Dictionary<(string Setor, string Item), (int Seguidas, DateTime Data, string Pergunta)> DetectarSequencias(
            IEnumerable<(string Id, InspecaoISP Dados)> inspecoes,
            IReadOnlyDictionary<string, Dictionary<string, ResultadoInspecao>> naoConformes)
        {
            var achados = new Dictionary<(string Setor, string Item), (int Seguidas, DateTime Data, string Pergunta)>();

            foreach (var grupo in inspecoes.GroupBy(i => (i.Dados.IdSetor, i.Dados.IdModeloChecklist)))
            {
                var corrida = new Dictionary<string, int>();

                foreach (var inspecao in grupo.OrderBy(i => i.Dados.DataHoraInicio.ToDateTime()))
                {
                    var proxima = new Dictionary<string, int>();

                    if (naoConformes.TryGetValue(inspecao.Id, out var atuais))
                    {
                        foreach (var (idItem, resultado) in atuais)
                        {
                            int seguidas = corrida.TryGetValue(idItem, out var anterior) ? anterior + 1 : 1;
                            proxima[idItem] = seguidas;

                            if (seguidas >= 2)
                            {
                                achados[(grupo.Key.IdSetor, idItem)] = (
                                    seguidas,
                                    inspecao.Dados.DataHoraInicio.ToDateTime(),
                                    resultado.DescricaoPerguntaRegistrada ?? string.Empty);
                            }
                        }
                    }

                    corrida = proxima;
                }
            }

            return achados;
        }
    }
}
