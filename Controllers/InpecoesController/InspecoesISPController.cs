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
        private readonly ChecklistService _checklists;
        private readonly RespostaService _respostas;

        public InspecoesISPController(FirestoreDb db, ChecklistService checklists, RespostaService respostas)
        {
            _db = db;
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
                Query consulta = Colecao;
                var agoraLocal = DateTime.Now;
                DateTime? de = periodo switch
                {
                    "semana" => ParaUtc(VigenciaService.InicioDaSemanaLocal(agoraLocal)),
                    "mes" => ParaUtc(new DateTime(agoraLocal.Year, agoraLocal.Month, 1)),
                    _ => null
                };
                if (de != null)
                    consulta = consulta.WhereGreaterThanOrEqualTo(nameof(InspecaoISP.DataHoraInicio), Timestamp.FromDateTime(de.Value));

                var inspecoes = (await consulta.GetSnapshotAsync()).Documents
                    .Select(d => (Id: d.Id, Dados: d.ConvertTo<InspecaoISP>()))
                    .Where(i => string.IsNullOrEmpty(idSetor) || i.Dados.IdSetor == idSetor)
                    .Where(i => string.IsNullOrEmpty(status) || i.Dados.Status == status)
                    .OrderByDescending(i => i.Dados.DataHoraInicio.ToDateTime())
                    .Take(200)
                    .ToList();

                var setores = await NomesAsync<SetorArea>(Colecoes.Setores, s => s.Nome);
                var usuarios = await NomesAsync<Usuario>(Colecoes.Usuarios, u => u.Nome);
                var checklists = (await _checklists.ListarAsync()).ToDictionary(c => c.Id, c => $"{c.Dados.Nome} v{c.Dados.Versao}");

                // Respostas das inspeções listadas (em blocos de 10)
                var respostasPorInspecao = new Dictionary<string, List<ResultadoInspecao>>();
                foreach (var bloco in inspecoes.Select(i => i.Id).Chunk(10))
                {
                    var snap = await _db.Collection(Colecoes.ResultadosInspecao)
                        .WhereIn(nameof(ResultadoInspecao.IdInspecao), bloco)
                        .GetSnapshotAsync();

                    foreach (var doc in snap.Documents)
                    {
                        var r = doc.ConvertTo<ResultadoInspecao>();
                        if (!respostasPorInspecao.TryGetValue(r.IdInspecao, out var lista))
                            respostasPorInspecao[r.IdInspecao] = lista = new List<ResultadoInspecao>();
                        lista.Add(r);
                    }
                }

                // Total de perguntas de cada inspeção: as do checklist na data em que ela começou
                var vinculosPorChecklist = new Dictionary<string, List<ChecklistPergunta>>();
                foreach (var bloco in inspecoes.Select(i => i.Dados.IdModeloChecklist).Distinct().Chunk(10))
                {
                    var snap = await _db.Collection(Colecoes.ChecklistPerguntas)
                        .WhereIn(nameof(ChecklistPergunta.IdModeloChecklist), bloco)
                        .GetSnapshotAsync();

                    foreach (var doc in snap.Documents)
                    {
                        var v = doc.ConvertTo<ChecklistPergunta>();
                        if (!vinculosPorChecklist.TryGetValue(v.IdModeloChecklist, out var lista))
                            vinculosPorChecklist[v.IdModeloChecklist] = lista = new List<ChecklistPergunta>();
                        lista.Add(v);
                    }
                }

                var linhas = new List<InspecaoLinha>();
                foreach (var (id, dados) in inspecoes)
                {
                    var respostas = respostasPorInspecao.TryGetValue(id, out var r) ? r : new List<ResultadoInspecao>();
                    var inicio = dados.DataHoraInicio.ToDateTime();

                    int total = vinculosPorChecklist.TryGetValue(dados.IdModeloChecklist, out var vinculos)
                        ? vinculos.Where(v => VigenciaService.Vigente(v, inicio)).Select(v => v.IdItemChecklist).Distinct().Count()
                        : 0;

                    int conformes = respostas.Count(x => x.RespostaColetada == RespostasPadrao.Conforme);
                    int naoConformes = respostas.Count(x => x.RespostaColetada == RespostasPadrao.NaoConforme);
                    decimal? taxa = conformes + naoConformes == 0
                        ? null
                        : Math.Round(conformes * 100m / (conformes + naoConformes), 1);

                    if (ncs && naoConformes == 0) continue;

                    linhas.Add(new InspecaoLinha(
                        id, inicio.ToLocalTime(),
                        setores.TryGetValue(dados.IdSetor ?? "", out var setor) ? setor : "—",
                        usuarios.TryGetValue(dados.IdInspetorUsuario ?? "", out var inspetor) ? inspetor : "—",
                        checklists.TryGetValue(dados.IdModeloChecklist ?? "", out var checklist) ? checklist : "—",
                        dados.Status, total, respostas.Count, conformes, naoConformes, taxa));
                }

                var ativo = await _checklists.ObterAtivoAsync();

                return new InspecoesIndexViewModel
                {
                    Inspecoes = linhas,
                    Setores = setores.OrderBy(s => s.Value).Select(s => new SetorOpcao(s.Key, s.Value)).ToList(),
                    Periodo = periodo,
                    IdSetor = idSetor,
                    Status = status,
                    ApenasNaoConformes = ncs,
                    ChecklistAtivo = ativo == null ? null : $"{ativo.Value.Dados.Nome} v{ativo.Value.Dados.Versao}"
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

            if (string.IsNullOrEmpty(idSetor) || !await ExisteAsync(Colecoes.Setores, idSetor))
                return await CreateComErro("Escolha o setor.");

            if (string.IsNullOrEmpty(idInspetor) || !await ExisteAsync(Colecoes.Usuarios, idInspetor))
                return await CreateComErro("Escolha o inspetor.");

            var inicioSemana = ParaUtc(VigenciaService.InicioDaSemanaLocal(DateTime.Now));
            var daSemana = (await Colecao.WhereEqualTo(nameof(InspecaoISP.IdSetor), idSetor).GetSnapshotAsync()).Documents
                .Select(d => (Id: d.Id, Dados: d.ConvertTo<InspecaoISP>()))
                .FirstOrDefault(i => i.Dados.Status != StatusInspecao.Cancelada
                                     && i.Dados.DataHoraInicio.ToDateTime() >= inicioSemana);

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

        // POST: Finalizar  (todas as perguntas precisam estar respondidas)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Finalizar(string id)
        {
            var inspecao = await ObterAsync(id);
            if (inspecao == null) return NotFound();

            if (inspecao.Status != StatusInspecao.EmAndamento)
            {
                TempData["Erro"] = "Só inspeções em andamento podem ser finalizadas.";
                return RedirectToAction(nameof(Details), new { id });
            }

            var vm = await MontarDetalheAsync(id, inspecao);
            if (vm.Respondidas < vm.Total)
            {
                TempData["Erro"] = $"Faltam {vm.Total - vm.Respondidas} pergunta(s) para finalizar a inspeção.";
                return RedirectToAction(nameof(Details), new { id });
            }

            inspecao.Status = StatusInspecao.Finalizada;
            inspecao.DataHoraFim = Timestamp.GetCurrentTimestamp();
            await Colecao.Document(id).SetAsync(inspecao);

            TempData["Sucesso"] = "Inspeção finalizada.";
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

            var idsRespostas = respostas.Select(d => d.Id).ToHashSet();
            var planos = (await _db.Collection(Colecoes.PlanosAcao).GetSnapshotAsync()).Documents
                .Select(d => d.ConvertTo<PlanoAcao5W2H>().IdResultadoInspecao);
            if (planos.Any(idsRespostas.Contains))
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

        private async Task<bool> ExisteAsync(string colecao, string id) =>
            (await _db.Collection(colecao).Document(id).GetSnapshotAsync()).Exists;

        private async Task<Dictionary<string, string>> NomesAsync<T>(string colecao, Func<T, string> nome)
        {
            var snapshot = await _db.Collection(colecao).GetSnapshotAsync();
            return snapshot.Documents.ToDictionary(d => d.Id, d => nome(d.ConvertTo<T>()));
        }

        private async Task CarregarListasAsync()
        {
            var setores = (await NomesAsync<SetorArea>(Colecoes.Setores, s => s.Nome))
                .OrderBy(s => s.Value).Select(s => new { Id = s.Key, Nome = s.Value }).ToList();
            ViewBag.Setores = new SelectList(setores, "Id", "Nome");

            var usuarios = (await NomesAsync<Usuario>(Colecoes.Usuarios, u => u.Nome))
                .OrderBy(u => u.Value).Select(u => new { Id = u.Key, Nome = u.Value }).ToList();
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

            var setor = await NomeDeAsync<SetorArea>(Colecoes.Setores, inspecao.IdSetor, s => s.Nome);
            var inspetor = await NomeDeAsync<Usuario>(Colecoes.Usuarios, inspecao.IdInspetorUsuario, u => u.Nome);

            var checklistSnap = await _db.Collection(Colecoes.ModelosChecklist).Document(inspecao.IdModeloChecklist).GetSnapshotAsync();
            var checklist = checklistSnap.Exists
                ? $"{checklistSnap.ConvertTo<ModeloChecklist>().Nome} v{checklistSnap.ConvertTo<ModeloChecklist>().Versao}"
                : "—";

            // Perguntas do checklist na data em que a inspeção começou
            var idsDoChecklist = (await _db.Collection(Colecoes.ChecklistPerguntas)
                    .WhereEqualTo(nameof(ChecklistPergunta.IdModeloChecklist), inspecao.IdModeloChecklist)
                    .GetSnapshotAsync()).Documents
                .Select(d => d.ConvertTo<ChecklistPergunta>())
                .Where(v => VigenciaService.Vigente(v, inicio))
                .Select(v => v.IdItemChecklist)
                .ToHashSet();

            var respostas = (await _db.Collection(Colecoes.ResultadosInspecao)
                    .WhereEqualTo(nameof(ResultadoInspecao.IdInspecao), id)
                    .GetSnapshotAsync()).Documents
                .Select(d => (Id: d.Id, Dados: d.ConvertTo<ResultadoInspecao>()))
                .ToList();
            var respostaPorItem = respostas.GroupBy(r => r.Dados.IdItemChecklist).ToDictionary(g => g.Key, g => g.First());

            var itens = (await _db.Collection(Colecoes.ItensChecklist).GetSnapshotAsync()).Documents
                .ToDictionary(d => d.Id, d => d.ConvertTo<ItemChecklist>());
            var topicos = await NomesAsync<Topico>(Colecoes.Topicos, t => t.Nome);

            // Plano de ação de cada resposta (resultado -> plano)
            var planoPorResultado = (await _db.Collection(Colecoes.PlanosAcao).GetSnapshotAsync()).Documents
                .Select(d => (Id: d.Id, Dados: d.ConvertTo<PlanoAcao5W2H>()))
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

        private async Task<string> NomeDeAsync<T>(string colecao, string? id, Func<T, string> nome)
        {
            if (string.IsNullOrEmpty(id)) return "—";

            var snapshot = await _db.Collection(colecao).Document(id).GetSnapshotAsync();
            return snapshot.Exists ? nome(snapshot.ConvertTo<T>()) : "—";
        }
    }
}
