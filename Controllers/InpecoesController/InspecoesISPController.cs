using Google.Cloud.Firestore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using ProjetoISP.Baldan.Models;
using ProjetoISP.Baldan.Models.Acesso;
using ProjetoISP.Baldan.Models.Checklist;
using ProjetoISP.Baldan.Models.Inspecoes;
using ProjetoISP.Baldan.Models.PlanosAcao;
using ProjetoISP.Baldan.Models.Setores;
using ProjetoISP.Baldan.Services;

namespace ProjetoISP.Baldan.Controllers
{
    /// <summary>
    /// Inspeções: é onde caem as respostas dadas pelos funcionários no celular (tela do celular virá depois).
    /// Aqui o administrador acompanha cada inspeção semanal e as respostas, com foto e plano de ação.
    /// </summary>
    public class InspecoesISPController : Controller
    {
        private static readonly string[] Periodos = { "semana", "mes", "todas" };

        private readonly FirestoreDb _db;
        private readonly FirestoreCacheService _cache;
        private readonly ChecklistService _checklists;
        private readonly RespostaService _respostas;

        public InspecoesISPController(
            FirestoreDb db,
            FirestoreCacheService cache,
            ChecklistService checklists,
            RespostaService respostas)
        {
            _db = db;
            _cache = cache;
            _checklists = checklists;
            _respostas = respostas;
        }

        private CollectionReference Colecao => _db.Collection(Colecoes.Inspecoes);

        // ------------------------------------------------------------------
        // Lista
        // GET: InspecoesISP?periodo=semana&idSetor=abc&status=Finalizada&ncs=true
        // ------------------------------------------------------------------
        public async Task<IActionResult> Index(string? periodo, string? idSetor, string? status, bool ncs = false)
        {
            periodo = periodo != null && Periodos.Contains(periodo) ? periodo : "semana";

            var vazio = new InspecoesIndexViewModel
            {
                Periodo = periodo,
                IdSetor = idSetor,
                Status = status,
                ApenasNaoConformes = ncs
            };

            var vm = await FirestoreCotaHelper.ExecutarOuPadraoAsync(async () =>
            {
                var agoraLocal = DateTime.Now;
                DateTime? de = periodo switch
                {
                    "semana" => ParaUtc(VigenciaService.InicioDaSemanaLocal(agoraLocal)),
                    "mes" => ParaUtc(new DateTime(agoraLocal.Year, agoraLocal.Month, 1)),
                    _ => null
                };

                // As inspeções do período vêm do cache; os filtros (setor, status, só não conformes) são feitos em
                // memória, então trocar de filtro não lê o Firestore de novo.
                var inspecoes = (await _cache.ObterInspecoesDesdeAsync(de))
                    .Where(i => !string.IsNullOrEmpty(i.Id))
                    .Where(i => string.IsNullOrEmpty(idSetor) || i.IdSetor == idSetor)
                    .Where(i => string.IsNullOrEmpty(status) || i.Status == status)
                    .OrderByDescending(i => i.DataHoraInicio.ToDateTime())
                    .Take(200)
                    .Select(i => (Id: i.Id!, Dados: i))
                    .ToList();

                var setores = (await _cache.ObterSetoresAsync())
                    .Where(s => !string.IsNullOrEmpty(s.Id))
                    .ToDictionary(s => s.Id!, s => s.Nome);
                var usuarios = (await _cache.ObterUsuariosAsync())
                    .Where(u => !string.IsNullOrEmpty(u.Id))
                    .ToDictionary(u => u.Id!, u => u.Nome);
                var modelos = await _checklists.ListarAsync();
                var checklists = modelos.ToDictionary(c => c.Id, c => $"{c.Dados.Nome} v{c.Dados.Versao}");

                // Contagem de respostas de cada inspeção listada. Inspeção finalizada/cancelada não muda mais,
                // então a contagem dela fica guardada: só as novas ou em andamento vão ao Firestore.
                var resumos = await _cache.ObterResumosRespostasAsync(inspecoes.Select(i => i.Dados));

                // Total de perguntas de cada inspeção: as do checklist na data em que ela começou (via cache)
                var vinculosPorChecklist = (await _cache.ObterChecklistPerguntasAsync())
                    .Where(v => !string.IsNullOrWhiteSpace(v.IdModeloChecklist))
                    .GroupBy(v => v.IdModeloChecklist)
                    .ToDictionary(g => g.Key, g => g.ToList());

                var linhas = new List<InspecaoLinha>();
                foreach (var (id, dados) in inspecoes)
                {
                    var resumo = resumos.TryGetValue(id, out var r) ? r : new ResumoRespostas(0, 0, 0);
                    var inicio = dados.DataHoraInicio.ToDateTime();

                    int total = vinculosPorChecklist.TryGetValue(dados.IdModeloChecklist, out var vinculos)
                        ? vinculos.Where(v => VigenciaService.Vigente(v, inicio)).Select(v => v.IdItemChecklist).Distinct().Count()
                        : 0;

                    int conformes = resumo.Conformes;
                    int naoConformes = resumo.NaoConformes;
                    decimal? taxa = conformes + naoConformes == 0
                        ? null
                        : Math.Round(conformes * 100m / (conformes + naoConformes), 1);

                    if (ncs && naoConformes == 0) continue;

                    linhas.Add(new InspecaoLinha(
                        id, inicio.ToLocalTime(),
                        setores.TryGetValue(dados.IdSetor ?? "", out var setor) ? setor : "—",
                        usuarios.TryGetValue(dados.IdInspetorUsuario ?? "", out var inspetor) ? inspetor : "—",
                        checklists.TryGetValue(dados.IdModeloChecklist ?? "", out var checklist) ? checklist : "—",
                        dados.Status, total, resumo.Total, conformes, naoConformes, taxa));
                }

                var agoraUtc = DateTime.UtcNow;
                var ativo = modelos
                    .Where(c => SituacaoChecklist.De(c.Dados, agoraUtc) == SituacaoChecklist.Ativo)
                    .OrderByDescending(c => c.Dados.AtivoDesde!.Value.ToDateTime())
                    .Select(c => $"{c.Dados.Nome} v{c.Dados.Versao}")
                    .FirstOrDefault();

                return new InspecoesIndexViewModel
                {
                    Inspecoes = linhas,
                    Setores = setores.OrderBy(s => s.Value).Select(s => new SetorOpcao(s.Key, s.Value)).ToList(),
                    Periodo = periodo,
                    IdSetor = idSetor,
                    Status = status,
                    ApenasNaoConformes = ncs,
                    ChecklistAtivo = ativo
                };
            }, vazio, HttpContext);

            return View(vm);
        }

        // ------------------------------------------------------------------
        // Tela da inspeção (respostas por tópico)
        // GET: InspecoesISP/Details/abc123
        // ------------------------------------------------------------------
        public async Task<IActionResult> Details(string id)
        {
            var inspecao = await ObterAsync(id);
            if (inspecao == null) return NotFound();

            var vm = await MontarDetalheAsync(id, inspecao);
            return View(vm);
        }

        // ------------------------------------------------------------------
        // Nova inspeção (para testes: no dia a dia ela nasce no celular)
        // ------------------------------------------------------------------
        public async Task<IActionResult> Create()
        {
            await CarregarListasAsync();
            return View();
        }

        // POST: InspecoesISP/Create  (um setor faz uma inspeção por semana, com o checklist ativo)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(string? idSetor, string? idInspetor)
        {
            var ativo = await _checklists.ObterAtivoAsync();
            if (ativo == null)
                return await CreateComErro("Não há checklist ativo nesta semana. Ative um em Checklists.");

            if (string.IsNullOrEmpty(idSetor) || !(await _cache.ObterSetoresAsync()).Any(s => s.Id == idSetor))
                return await CreateComErro("Escolha o setor.");

            if (string.IsNullOrEmpty(idInspetor) || !(await _cache.ObterUsuariosAsync()).Any(u => u.Id == idInspetor))
                return await CreateComErro("Escolha o inspetor.");

            var inicioSemana = ParaUtc(VigenciaService.InicioDaSemanaLocal(DateTime.Now));

            // Lê só as inspeções da semana (antes lia o histórico inteiro do setor, que cresce toda semana).
            // Esta checagem não usa o cache: precisa enxergar uma inspeção criada agora há pouco.
            var daSemana = (await Colecao
                    .WhereGreaterThanOrEqualTo(nameof(InspecaoISP.DataHoraInicio), Timestamp.FromDateTime(inicioSemana))
                    .GetSnapshotAsync()).Documents
                .Select(d => (Id: d.Id, Dados: d.ConvertTo<InspecaoISP>()))
                .FirstOrDefault(i => i.Dados.IdSetor == idSetor && i.Dados.Status != StatusInspecao.Cancelada);

            if (daSemana.Dados != null)
            {
                TempData["Erro"] = "Este setor já tem uma inspeção nesta semana. Continue por ela.";
                return RedirectToAction(nameof(Details), new { id = daSemana.Id });
            }

            var inspecao = new InspecaoISP
            {
                DataHoraInicio = Timestamp.GetCurrentTimestamp(),
                DataHoraFim = null,
                Status = StatusInspecao.EmAndamento,
                IdModeloChecklist = ativo.Value.Id,
                IdInspetorUsuario = idInspetor,
                IdSetor = idSetor
            };

            var documento = await Colecao.AddAsync(inspecao);
            _cache.Invalidar(Colecoes.Inspecoes);
            TempData["Sucesso"] = "Inspeção iniciada com o checklist ativo.";
            return RedirectToAction(nameof(Details), new { id = documento.Id });
        }

        // POST: InspecoesISPController/Responder  (uso de teste; o celular usará a mesma regra)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Responder(
            string id, string? idItem, string? resposta, string? observacoes, string? urlFoto)
        {
            var resultado = await _respostas.RegistrarAsync(id, idItem, resposta, observacoes, urlFoto, fotoCaminho: null);

            if (!resultado.Sucesso)
                TempData["Erro"] = resultado.Erro;
            else if (resposta == RespostasPadrao.NaoConforme)
                TempData["Sucesso"] = "Não conformidade registrada. Elabore o plano de ação na própria pergunta.";
            else
                TempData["Sucesso"] = "Resposta registrada.";

            return RedirectToAction(nameof(Details), "InspecoesISP", new { id }, "p_" + idItem);
        }

        // POST: Finalizar  (grava todas as respostas do rascunho no navegador e finaliza a inspeção)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Finalizar(string id, string? respostasJson)
        {
            var inspecao = await ObterAsync(id);
            if (inspecao == null) return NotFound();

            List<RespostaLoteItem> itens;
            try
            {
                itens = string.IsNullOrWhiteSpace(respostasJson)
                    ? new List<RespostaLoteItem>()
                    : System.Text.Json.JsonSerializer.Deserialize<List<RespostaLoteItem>>(
                        respostasJson,
                        new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                      ?? new List<RespostaLoteItem>();
            }
            catch
            {
                TempData["Erro"] = "Não foi possível ler as respostas enviadas. Tente finalizar novamente.";
                return RedirectToAction(nameof(Details), new { id });
            }

            var resultado = await _respostas.RegistrarLoteEFinalizarAsync(id, inspecao, itens);
            if (!resultado.Sucesso)
            {
                TempData["Erro"] = resultado.Erro;
                return RedirectToAction(nameof(Details), new { id });
            }

            _cache.Invalidar(Colecoes.Inspecoes);
            _cache.Invalidar(Colecoes.ResultadosInspecao);
            _cache.InvalidarResumoInspecao(id);
            TempData["Sucesso"] = "Inspeção finalizada e respostas registradas.";
            return RedirectToAction(nameof(Details), new { id });
        }

        // POST: Cancelar
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Cancelar(string id)
        {
            var inspecao = await ObterAsync(id);
            if (inspecao == null) return NotFound();

            if (inspecao.Status != StatusInspecao.EmAndamento)
            {
                TempData["Erro"] = "Só inspeções em andamento podem ser canceladas.";
                return RedirectToAction(nameof(Details), new { id });
            }

            inspecao.Status = StatusInspecao.Cancelada;
            inspecao.DataHoraFim = Timestamp.GetCurrentTimestamp();
            await Colecao.Document(id).SetAsync(inspecao);
            _cache.Invalidar(Colecoes.Inspecoes);
            _cache.InvalidarResumoInspecao(id);

            TempData["Sucesso"] = "Inspeção cancelada.";
            return RedirectToAction(nameof(Details), new { id });
        }

        // POST: Excluir  (só em andamento ou cancelada, e sem plano de ação ligado às respostas)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Excluir(string id)
        {
            var inspecao = await ObterAsync(id);
            if (inspecao == null) return NotFound();

            if (inspecao.Status == StatusInspecao.Finalizada)
            {
                TempData["Erro"] = "Inspeções finalizadas não podem ser excluídas.";
                return RedirectToAction(nameof(Details), new { id });
            }

            var respostas = (await _db.Collection(Colecoes.ResultadosInspecao)
                    .WhereEqualTo(nameof(ResultadoInspecao.IdInspecao), id)
                    .GetSnapshotAsync()).Documents;

            // Procura plano ligado às respostas desta inspeção (lê só os planos encontrados, não a coleção inteira)
            bool temPlano = false;
            foreach (var bloco in respostas.Select(d => d.Id).Chunk(10))
            {
                var encontrados = await _db.Collection(Colecoes.PlanosAcao)
                    .WhereIn(nameof(PlanoAcao5W2H.IdResultadoInspecao), bloco)
                    .Limit(1)
                    .GetSnapshotAsync();
                if (encontrados.Count > 0) { temPlano = true; break; }
            }

            if (temPlano)
            {
                TempData["Erro"] = "Não é possível excluir: há plano de ação ligado a respostas desta inspeção.";
                return RedirectToAction(nameof(Details), new { id });
            }

            foreach (var bloco in respostas.Select(d => d.Reference).Append(Colecao.Document(id)).Chunk(400))
            {
                var batch = _db.StartBatch();
                foreach (var referencia in bloco) batch.Delete(referencia);
                await batch.CommitAsync();
            }

            _cache.Invalidar(Colecoes.Inspecoes, Colecoes.ResultadosInspecao);
            _cache.InvalidarResumoInspecao(id);

            TempData["Sucesso"] = "Inspeção excluída.";
            return RedirectToAction(nameof(Index));
        }

        // ---------- Auxiliares ----------

        private static DateTime ParaUtc(DateTime local) =>
            DateTime.SpecifyKind(local, DateTimeKind.Local).ToUniversalTime();

        private async Task<InspecaoISP?> ObterAsync(string? id)
        {
            if (string.IsNullOrEmpty(id)) return null;

            var snapshot = await Colecao.Document(id).GetSnapshotAsync();
            return snapshot.Exists ? snapshot.ConvertTo<InspecaoISP>() : null;
        }

        private async Task CarregarListasAsync()
        {
            var setores = (await _cache.ObterSetoresAsync())
                .OrderBy(s => s.Nome).Select(s => new { s.Id, s.Nome }).ToList();
            ViewBag.Setores = new SelectList(setores, "Id", "Nome");

            var usuarios = (await _cache.ObterUsuariosAsync())
                .OrderBy(u => u.Nome).Select(u => new { u.Id, u.Nome }).ToList();
            ViewBag.Inspetores = new SelectList(usuarios, "Id", "Nome");

            var ativo = await _checklists.ObterAtivoAsync();
            ViewBag.ChecklistAtivo = ativo == null ? null : $"{ativo.Value.Dados.Nome} v{ativo.Value.Dados.Versao}";
        }

        private async Task<IActionResult> CreateComErro(string mensagem)
        {
            ModelState.AddModelError(string.Empty, mensagem);
            await CarregarListasAsync();
            return View();
        }

        // Monta a tela: perguntas do checklist (na data da inspeção) agrupadas por tópico, com as respostas
        private async Task<InspecaoDetalheViewModel> MontarDetalheAsync(string id, InspecaoISP inspecao)
        {
            var inicio = inspecao.DataHoraInicio.ToDateTime();

            // Setor, inspetor, checklist, perguntas, tópicos e vínculos são cadastros: vêm do cache.
            // Só as respostas desta inspeção são lidas ao vivo (precisam aparecer assim que forem dadas).
            var setor = (await _cache.ObterSetoresAsync()).FirstOrDefault(s => s.Id == inspecao.IdSetor)?.Nome ?? "—";
            var inspetor = (await _cache.ObterUsuariosAsync()).FirstOrDefault(u => u.Id == inspecao.IdInspetorUsuario)?.Nome ?? "—";

            var modelo = (await _checklists.ListarAsync()).FirstOrDefault(c => c.Id == inspecao.IdModeloChecklist);
            var checklist = modelo.Dados != null ? $"{modelo.Dados.Nome} v{modelo.Dados.Versao}" : "—";

            // Perguntas do checklist na data em que a inspeção começou
            var idsDoChecklist = (await _cache.ObterChecklistPerguntasAsync())
                .Where(v => v.IdModeloChecklist == inspecao.IdModeloChecklist && VigenciaService.Vigente(v, inicio))
                .Select(v => v.IdItemChecklist)
                .ToHashSet();

            var respostas = (await _db.Collection(Colecoes.ResultadosInspecao)
                    .WhereEqualTo(nameof(ResultadoInspecao.IdInspecao), id)
                    .GetSnapshotAsync()).Documents
                .Select(d => (Id: d.Id, Dados: d.ConvertTo<ResultadoInspecao>()))
                .ToList();
            var respostaPorItem = respostas.GroupBy(r => r.Dados.IdItemChecklist).ToDictionary(g => g.Key, g => g.First());

            var itens = (await _cache.ObterItensChecklistAsync())
                .Where(i => !string.IsNullOrEmpty(i.Id))
                .ToDictionary(i => i.Id!, i => i);
            var topicos = (await _cache.ObterTopicosAsync())
                .Where(t => !string.IsNullOrEmpty(t.Id))
                .ToDictionary(t => t.Id!, t => t.Nome);

            // Plano de ação de cada resposta (resultado -> plano), a partir do cache de planos
            var planoPorResultado = (await _cache.ObterPlanosAsync())
                .Where(p => !string.IsNullOrEmpty(p.Id))
                .Select(p => (Id: p.Id!, Dados: p))
                .GroupBy(p => p.Dados.IdResultadoInspecao)
                .ToDictionary(g => g.Key, g => g.First());

            // Perguntas = as do checklist + as que foram respondidas (mesmo que depois saíram do checklist)
            var idsPerguntas = idsDoChecklist.Union(respostaPorItem.Keys).ToList();

            var linhas = idsPerguntas
                .Select(idItem =>
                {
                    itens.TryGetValue(idItem, out var item);
                    respostaPorItem.TryGetValue(idItem, out var resposta);

                    // O texto é o da época da resposta; sem resposta, o texto atual da pergunta
                    var texto = resposta.Dados?.DescricaoPerguntaRegistrada
                                ?? item?.DescricaoPergunta
                                ?? "(pergunta removida)";

                    var topico = item?.IdTopico != null && topicos.TryGetValue(item.IdTopico, out var nome) ? nome : "Sem tópico";

                    string? idPlano = null, statusPlano = null;
                    if (resposta.Id != null && planoPorResultado.TryGetValue(resposta.Id, out var plano))
                    {
                        idPlano = plano.Id;
                        statusPlano = plano.Dados.Status;
                    }

                    return (Topico: topico,
                            Ordem: item?.DataCriacao.ToDateTime() ?? DateTime.MinValue,
                            Linha: new RespostaPergunta(idItem, texto, resposta.Dados, resposta.Id, idPlano, statusPlano));
                })
                .ToList();

            var grupos = linhas
                .GroupBy(l => l.Topico)
                .OrderBy(g => g.Key)
                .Select(g => new GrupoTopico(g.Key, g.OrderBy(l => l.Ordem).Select(l => l.Linha).ToList()))
                .ToList();

            int conformes = respostas.Count(r => r.Dados.RespostaColetada == RespostasPadrao.Conforme);
            int naoConformes = respostas.Count(r => r.Dados.RespostaColetada == RespostasPadrao.NaoConforme);

            return new InspecaoDetalheViewModel
            {
                Id = id,
                Inspecao = inspecao,
                Setor = setor,
                Inspetor = inspetor,
                Checklist = checklist,
                Grupos = grupos,
                Total = idsPerguntas.Count,
                Respondidas = respostas.Count,
                Conformes = conformes,
                NaoConformes = naoConformes,
                NaoAplicaveis = respostas.Count(r => r.Dados.RespostaColetada == RespostasPadrao.NaoAplicavel),
                Taxa = conformes + naoConformes == 0 ? null : Math.Round(conformes * 100m / (conformes + naoConformes), 1),
                NaoConformesSemPlano = linhas.Count(l =>
                    l.Linha.Resposta?.RespostaColetada == RespostasPadrao.NaoConforme && l.Linha.IdPlano == null)
            };
        }
    }
}
