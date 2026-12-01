using System.Collections.Concurrent;
using Google.Cloud.Firestore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Primitives;
using ProjetoISP.Baldan.Models.Acesso;
using ProjetoISP.Baldan.Models.Checklist;
using ProjetoISP.Baldan.Models.Inspecoes;
using ProjetoISP.Baldan.Models.PlanosAcao;
using ProjetoISP.Baldan.Models.Setores;

namespace ProjetoISP.Baldan.Services
{
    /// <summary>Contagem das respostas de uma inspeção (o que a lista de inspeções precisa mostrar).</summary>
    public record ResumoRespostas(int Total, int Conformes, int NaoConformes);

    /// <summary>
    /// Cache em memória central do sistema. Existe para gastar o mínimo possível da cota do Firestore
    /// (cada documento lido conta como uma leitura).
    ///
    /// Camadas:
    ///  1) Catálogo (Unidades, Setores, Tópicos, Usuários, Checklists, Perguntas, Vínculos): muda pouco.
    ///  2) Movimento (planos, não conformidades, inspeções): muda mais, então vale por pouco tempo.
    ///  3) Derivados (painel, uso das perguntas): resultado de contas pesadas, guardado pronto.
    ///
    /// Regras:
    ///  - Toda gravação feita por este sistema chama Invalidar(...) com as coleções que mudou; tudo que
    ///    depende delas (inclusive os derivados) é descartado junto.
    ///  - Gravações feitas por fora (celular, console do Firebase) aparecem quando o tempo de validade acaba.
    ///  - Se o Firestore devolver "cota excedida", a tela continua com o último dado bom (mesmo vencido)
    ///    em vez de ficar vazia.
    ///
    /// Tempos ajustáveis no appsettings.json (opcional), em minutos:
    ///   "Cache": { "MinutosCatalogo": 10, "MinutosMovimento": 3, "MinutosPainel": 5, "MinutosUsoPerguntas": 15 }
    /// </summary>
    public class FirestoreCacheService
    {
        private static readonly TimeSpan TtlImutavel = TimeSpan.FromHours(6);

        private readonly TimeSpan _ttlCatalogo;
        private readonly TimeSpan _ttlMovimento;

        /// <summary>Validade do painel (tela inicial).</summary>
        public TimeSpan TtlPainel { get; }

        /// <summary>Validade da análise de uso das perguntas (aviso de "não aplicável" repetido).</summary>
        public TimeSpan TtlUsoPerguntas { get; }

        private readonly FirestoreDb _db;
        private readonly IMemoryCache _cache;
        private readonly ILogger<FirestoreCacheService> _logger;
        private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new();
        private readonly ConcurrentDictionary<string, object> _ultimosValidos = new();
        private readonly ConcurrentDictionary<string, CancellationTokenSource> _tokens = new();

        public FirestoreCacheService(
            FirestoreDb db, IMemoryCache cache, IConfiguration configuracao, ILogger<FirestoreCacheService> logger)
        {
            _db = db;
            _cache = cache;
            _logger = logger;

            TimeSpan Minutos(string chave, int padrao)
            {
                var valor = configuracao.GetValue<int?>("Cache:" + chave);
                return TimeSpan.FromMinutes(valor is > 0 ? valor.Value : padrao);
            }

            _ttlCatalogo = Minutos("MinutosCatalogo", 10);
            _ttlMovimento = Minutos("MinutosMovimento", 3);
            TtlPainel = Minutos("MinutosPainel", 5);
            TtlUsoPerguntas = Minutos("MinutosUsoPerguntas", 15);
        }

        // ------------------------------------------------------------------
        // Catálogo
        // ------------------------------------------------------------------

        public Task<List<Unidade>> ObterUnidadesAsync() =>
            ObterColecaoAsync(Colecoes.Unidades, d => d.ConvertTo<Unidade>(), _ttlCatalogo);

        public Task<List<SetorArea>> ObterSetoresAsync() =>
            ObterColecaoAsync(Colecoes.Setores, d => d.ConvertTo<SetorArea>(), _ttlCatalogo);

        public Task<List<Topico>> ObterTopicosAsync() =>
            ObterColecaoAsync(Colecoes.Topicos, d => d.ConvertTo<Topico>(), _ttlCatalogo);

        public Task<List<Usuario>> ObterUsuariosAsync() =>
            ObterColecaoAsync(Colecoes.Usuarios, d => d.ConvertTo<Usuario>(), _ttlCatalogo);

        public Task<List<ItemChecklist>> ObterItensChecklistAsync() =>
            ObterColecaoAsync(Colecoes.ItensChecklist, d => d.ConvertTo<ItemChecklist>(), _ttlCatalogo);

        public Task<List<ChecklistPergunta>> ObterChecklistPerguntasAsync() =>
            ObterColecaoAsync(Colecoes.ChecklistPerguntas, d => d.ConvertTo<ChecklistPergunta>(), _ttlCatalogo);

        public Task<List<(string Id, ModeloChecklist Dados)>> ObterModelosChecklistAsync() =>
            ObterColecaoAsync(Colecoes.ModelosChecklist, d => (Id: d.Id, Dados: d.ConvertTo<ModeloChecklist>()), _ttlCatalogo);

        // ------------------------------------------------------------------
        // Movimento (muda mais; validade curta)
        // ------------------------------------------------------------------

        /// <summary>Todos os planos de ação.</summary>
        public Task<List<PlanoAcao5W2H>> ObterPlanosAsync() =>
            ObterColecaoAsync(Colecoes.PlanosAcao, d => d.ConvertTo<PlanoAcao5W2H>(), _ttlMovimento);

        /// <summary>Todas as respostas "Não conforme" (de qualquer inspeção).</summary>
        public Task<List<ResultadoInspecao>> ObterNaoConformesAsync() =>
            ObterOuCriarAsync("fs_cache:naoConformes", _ttlMovimento, new[] { Colecoes.ResultadosInspecao }, async () =>
            {
                var snapshot = await _db.Collection(Colecoes.ResultadosInspecao)
                    .WhereEqualTo(nameof(ResultadoInspecao.RespostaColetada), RespostasPadrao.NaoConforme)
                    .GetSnapshotAsync();
                return snapshot.Documents.Select(d => d.ConvertTo<ResultadoInspecao>()).ToList();
            });

        /// <summary>Todas as inspeções finalizadas (base da regra de reincidência).</summary>
        public Task<List<InspecaoISP>> ObterInspecoesFinalizadasAsync() =>
            ObterOuCriarAsync("fs_cache:inspecoesFinalizadas", _ttlMovimento, new[] { Colecoes.Inspecoes }, async () =>
            {
                var snapshot = await _db.Collection(Colecoes.Inspecoes)
                    .WhereEqualTo(nameof(InspecaoISP.Status), StatusInspecao.Finalizada)
                    .GetSnapshotAsync();
                return snapshot.Documents.Select(d => d.ConvertTo<InspecaoISP>()).ToList();
            });

        /// <summary>
        /// Inspeções iniciadas a partir de uma data (null = todas). Os filtros de setor, status etc.
        /// são feitos em memória pela tela, então mudar o filtro não lê o Firestore de novo.
        /// </summary>
        public Task<List<InspecaoISP>> ObterInspecoesDesdeAsync(DateTime? deUtc) =>
            ObterOuCriarAsync($"fs_cache:inspecoes:{(deUtc.HasValue ? deUtc.Value.Ticks.ToString() : "todas")}",
                _ttlMovimento, new[] { Colecoes.Inspecoes }, async () =>
            {
                Query consulta = _db.Collection(Colecoes.Inspecoes);
                if (deUtc.HasValue)
                    consulta = consulta.WhereGreaterThanOrEqualTo(
                        nameof(InspecaoISP.DataHoraInicio), Timestamp.FromDateTime(deUtc.Value));

                var snapshot = await consulta.GetSnapshotAsync();
                return snapshot.Documents.Select(d => d.ConvertTo<InspecaoISP>()).ToList();
            });

        // ------------------------------------------------------------------
        // Resumo de respostas por inspeção
        // ------------------------------------------------------------------

        /// <summary>
        /// Total / conformes / não conformes de cada inspeção. Inspeção finalizada ou cancelada não recebe mais
        /// respostas, então o resumo dela fica guardado por horas; a em andamento vale por pouco tempo
        /// (e é descartada quando uma resposta é registrada por aqui).
        /// </summary>
        public async Task<Dictionary<string, ResumoRespostas>> ObterResumosRespostasAsync(IEnumerable<InspecaoISP> inspecoes)
        {
            var resultado = new Dictionary<string, ResumoRespostas>();
            var faltantes = new List<InspecaoISP>();

            foreach (var inspecao in inspecoes.Where(i => !string.IsNullOrEmpty(i.Id)))
            {
                if (_cache.TryGetValue(ChaveResumo(inspecao.Id!), out ResumoRespostas? emCache) && emCache != null)
                    resultado[inspecao.Id!] = emCache;
                else
                    faltantes.Add(inspecao);
            }

            // A consulta "in" aceita poucos valores por vez: busca em blocos de 10 inspeções.
            foreach (var bloco in faltantes.Chunk(10))
            {
                var ids = bloco.Select(i => i.Id!).ToArray();
                var snapshot = await _db.Collection(Colecoes.ResultadosInspecao)
                    .WhereIn(nameof(ResultadoInspecao.IdInspecao), ids)
                    .GetSnapshotAsync();

                var porInspecao = snapshot.Documents
                    .Select(d => d.ConvertTo<ResultadoInspecao>())
                    .GroupBy(r => r.IdInspecao)
                    .ToDictionary(g => g.Key, g => g.ToList());

                foreach (var inspecao in bloco)
                {
                    var lista = porInspecao.TryGetValue(inspecao.Id!, out var respostas) ? respostas : new List<ResultadoInspecao>();
                    var resumo = new ResumoRespostas(
                        lista.Count,
                        lista.Count(r => r.RespostaColetada == RespostasPadrao.Conforme),
                        lista.Count(r => r.RespostaColetada == RespostasPadrao.NaoConforme));

                    _cache.Set(ChaveResumo(inspecao.Id!), resumo,
                        inspecao.Status == StatusInspecao.EmAndamento ? TimeSpan.FromMinutes(1) : TtlImutavel);
                    resultado[inspecao.Id!] = resumo;
                }
            }

            return resultado;
        }

        /// <summary>Descarta o resumo de uma inspeção (use depois de registrar ou apagar respostas dela).</summary>
        public void InvalidarResumoInspecao(string? idInspecao)
        {
            if (!string.IsNullOrEmpty(idInspecao))
                _cache.Remove(ChaveResumo(idInspecao));
        }

        // ------------------------------------------------------------------
        // Resultado -> setor (usado pela lista de planos)
        // ------------------------------------------------------------------

        /// <summary>
        /// Para cada resposta (resultado), o id do setor onde ela foi dada (resultado -> inspeção -> setor).
        /// Essa ligação nunca muda, então cada documento é lido uma única vez (e em uma só chamada),
        /// em vez de duas leituras por plano a cada abertura da lista.
        /// </summary>
        public async Task<Dictionary<string, string>> ObterSetorDosResultadosAsync(IEnumerable<string?> idsResultados)
        {
            var mapa = new Dictionary<string, string>();
            var faltam = new List<string>();

            foreach (var id in idsResultados.Where(x => !string.IsNullOrEmpty(x)).Select(x => x!).Distinct())
            {
                if (_cache.TryGetValue($"fs_cache:res-setor:{id}", out string? setor) && setor != null)
                    mapa[id] = setor;
                else
                    faltam.Add(id);
            }

            if (faltam.Count == 0) return mapa;

            var docsResultados = await _db.GetAllSnapshotsAsync(
                faltam.Select(id => _db.Collection(Colecoes.ResultadosInspecao).Document(id)));
            var inspecaoDoResultado = docsResultados
                .Where(d => d.Exists)
                .ToDictionary(d => d.Id, d => d.ConvertTo<ResultadoInspecao>().IdInspecao);

            var setorDaInspecao = new Dictionary<string, string>();
            var inspecoesFaltam = new List<string>();
            foreach (var idInspecao in inspecaoDoResultado.Values.Where(x => !string.IsNullOrEmpty(x)).Distinct())
            {
                if (_cache.TryGetValue($"fs_cache:insp-setor:{idInspecao}", out string? setor) && setor != null)
                    setorDaInspecao[idInspecao] = setor;
                else
                    inspecoesFaltam.Add(idInspecao);
            }

            if (inspecoesFaltam.Count > 0)
            {
                var docsInspecoes = await _db.GetAllSnapshotsAsync(
                    inspecoesFaltam.Select(id => _db.Collection(Colecoes.Inspecoes).Document(id)));

                foreach (var doc in docsInspecoes.Where(d => d.Exists))
                {
                    var idSetor = doc.ConvertTo<InspecaoISP>().IdSetor;
                    if (string.IsNullOrEmpty(idSetor)) continue;

                    setorDaInspecao[doc.Id] = idSetor;
                    _cache.Set($"fs_cache:insp-setor:{doc.Id}", idSetor, TtlImutavel);
                }
            }

            foreach (var (idResultado, idInspecao) in inspecaoDoResultado)
            {
                if (idInspecao != null && setorDaInspecao.TryGetValue(idInspecao, out var idSetor))
                {
                    mapa[idResultado] = idSetor;
                    _cache.Set($"fs_cache:res-setor:{idResultado}", idSetor, TtlImutavel);
                }
            }

            return mapa;
        }

        // ------------------------------------------------------------------
        // Invalidação
        // ------------------------------------------------------------------

        /// <summary>
        /// Descarta uma ou mais coleções do cache — e tudo que foi calculado a partir delas (painel, análises etc.).
        /// Chame depois de criar, editar ou excluir documentos da coleção.
        /// </summary>
        public void Invalidar(params string[] colecoes)
        {
            foreach (var colecao in colecoes.Distinct())
            {
                _cache.Remove(Chave(colecao));

                // Cancelar avisa todos os valores que dependem desta coleção. (Sem Dispose: quem pegou o aviso
                // antes de uma leitura em andamento ainda precisa poder usá-lo.)
                if (_tokens.TryRemove(colecao, out var origem))
                    origem.Cancel();
            }
        }

        // ------------------------------------------------------------------
        // Núcleo
        // ------------------------------------------------------------------

        /// <summary>
        /// Devolve o valor guardado ou o calcula (uma única vez, mesmo com várias requisições ao mesmo tempo).
        /// O valor some quando o tempo acaba ou quando alguma das coleções em "dependencias" é invalidada.
        /// Se a cota do Firestore estourar e houver um valor antigo, devolve o antigo.
        /// </summary>
        public async Task<T> ObterOuCriarAsync<T>(
            string chave, TimeSpan validade, IEnumerable<string> dependencias, Func<Task<T>> fabrica) where T : class
        {
            if (_cache.TryGetValue(chave, out T? emCache) && emCache != null)
                return emCache;

            var semaforo = _locks.GetOrAdd(chave, _ => new SemaphoreSlim(1, 1));
            await semaforo.WaitAsync();
            try
            {
                if (_cache.TryGetValue(chave, out emCache) && emCache != null)
                    return emCache;

                // Pega os "avisos de mudança" ANTES de ler: se alguém gravar durante a leitura,
                // o valor lido já nasce descartado em vez de ficar velho no cache.
                var tokens = dependencias.Select(d => TokenDe(d).Token).ToList();

                T valor;
                try
                {
                    valor = await fabrica();
                }
                catch (Exception ex) when (ex.EhCotaExcedida() && _ultimosValidos.TryGetValue(chave, out var antigo) && antigo is T anterior)
                {
                    _logger.LogWarning(ex, "Cota do Firestore excedida; usando o último dado guardado de {Chave}.", chave);

                    // Segura por 1 minuto para não bater no Firestore a cada clique enquanto a cota está estourada.
                    _cache.Set(chave, anterior, TimeSpan.FromMinutes(1));
                    return anterior;
                }

                var opcoes = new MemoryCacheEntryOptions { AbsoluteExpirationRelativeToNow = validade };
                foreach (var token in tokens)
                    opcoes.AddExpirationToken(new CancellationChangeToken(token));

                _cache.Set(chave, valor, opcoes);
                _ultimosValidos[chave] = valor;
                return valor;
            }
            finally
            {
                semaforo.Release();
            }
        }

        private Task<List<T>> ObterColecaoAsync<T>(string colecao, Func<DocumentSnapshot, T> conversor, TimeSpan validade) =>
            ObterOuCriarAsync(Chave(colecao), validade, new[] { colecao }, async () =>
            {
                var snapshot = await _db.Collection(colecao).GetSnapshotAsync();
                return snapshot.Documents.Select(conversor).ToList();
            });

        private CancellationTokenSource TokenDe(string colecao) =>
            _tokens.GetOrAdd(colecao, _ => new CancellationTokenSource());

        private static string Chave(string colecao) => $"fs_cache:{colecao}";

        private static string ChaveResumo(string idInspecao) => $"fs_cache:resumo:{idInspecao}";
    }
}
