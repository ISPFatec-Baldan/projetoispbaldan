using Google.Cloud.Firestore;
using Microsoft.AspNetCore.Mvc;
using ProjetoISP.Baldan.Models.Checklist;
using ProjetoISP.Baldan.Models.Inspecoes;
using ProjetoISP.Baldan.Services;

namespace ProjetoISP.Baldan.Controllers
{
    /// <summary>
    /// Checklists e suas versões. Vale para todos os setores. Só um checklist fica ativo por vez, e ativar ou
    /// trocar o checklist passa a valer na próxima semana (segunda-feira).
    /// </summary>
    public class ModeloChecklistController : Controller
    {
        private readonly FirestoreDb _db;
        private readonly FirestoreCacheService _cache;
        private readonly ChecklistService _checklists;
        private readonly VigenciaService _vigencia;

        public ModeloChecklistController(
            FirestoreDb db,
            FirestoreCacheService cache,
            ChecklistService checklists,
            VigenciaService vigencia)
        {
            _db = db;
            _cache = cache;
            _checklists = checklists;
            _vigencia = vigencia;
        }

        private CollectionReference Colecao => _db.Collection(Colecoes.ModelosChecklist);

        // GET: ModeloChecklist
        public async Task<IActionResult> Index()
        {
            var cartoes = await FirestoreCotaHelper.ExecutarOuPadraoAsync(async () =>
            {
                var agora = DateTime.UtcNow;
                var lista = await _checklists.ListarAsync();

                // Perguntas de cada checklist: vínculos ainda não encerrados, de perguntas ativas (via cache)
                var itensAtivos = (await _cache.ObterItensChecklistAsync())
                    .Where(i => i.Ativo && !string.IsNullOrEmpty(i.Id))
                    .Select(i => i.Id!)
                    .ToHashSet();

                var contagem = (await _cache.ObterChecklistPerguntasAsync())
                    .Where(v => !string.IsNullOrWhiteSpace(v.IdModeloChecklist))
                    .Where(v => v.VigenteAte == null || v.VigenteAte.Value.ToDateTime() > agora)
                    .Where(v => itensAtivos.Contains(v.IdItemChecklist))
                    .GroupBy(v => v.IdModeloChecklist)
                    .ToDictionary(g => g.Key, g => g.Select(v => v.IdItemChecklist).Distinct().Count());

                return lista
                    .Select(c => new ChecklistCartao(
                        c.Id, c.Dados.Nome, c.Dados.Versao,
                        SituacaoChecklist.De(c.Dados, agora),
                        contagem.TryGetValue(c.Id, out var total) ? total : 0,
                        c.Dados.AtivoDesde?.ToDateTime().ToLocalTime(),
                        c.Dados.AtivoAte?.ToDateTime().ToLocalTime()))
                    .OrderBy(c => OrdemDaSituacao(c.Situacao))
                    .ThenBy(c => c.Nome)
                    .ThenByDescending(c => c.Versao)
                    .ToList();
            }, new List<ChecklistCartao>(), HttpContext);

            ViewBag.TextoVigencia = _vigencia.TextoVigencia();
            return View(cartoes);
        }

        // GET: ModeloChecklist/Create
        public IActionResult Create() => View();

        // POST: ModeloChecklist/Create  (nasce como rascunho; depois é só ativar)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create([Bind("Nome,Versao")] ModeloChecklist modelo)
        {
            await ValidarAsync(modelo, idAtual: null);
            if (!ModelState.IsValid) return View(modelo);

            modelo.Nome = modelo.Nome.Trim();
            modelo.Versao = modelo.Versao.Trim();
            modelo.DataCriacao = Timestamp.GetCurrentTimestamp();

            await Colecao.AddAsync(modelo);
            _cache.Invalidar(Colecoes.ModelosChecklist);

            TempData["Sucesso"] = "Checklist criado como rascunho. Cadastre as perguntas e depois ative.";
            return RedirectToAction(nameof(Index));
        }

        // GET: ModeloChecklist/Edit/abc123
        public async Task<IActionResult> Edit(string id)
        {
            var modelo = await ObterAsync(id);
            if (modelo == null) return NotFound();
            return View(modelo);
        }

        // POST: ModeloChecklist/Edit/abc123
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(string id, [Bind("Id,Nome,Versao")] ModeloChecklist modelo)
        {
            if (id != modelo.Id) return NotFound();

            var existente = await ObterAsync(id);
            if (existente == null) return NotFound();

            await ValidarAsync(modelo, idAtual: id);
            if (!ModelState.IsValid) return View(modelo);

            existente.Nome = modelo.Nome.Trim();
            existente.Versao = modelo.Versao.Trim();
            await Colecao.Document(id).SetAsync(existente);
            _cache.Invalidar(Colecoes.ModelosChecklist);

            return RedirectToAction(nameof(Index));
        }

        // POST: ModeloChecklist/Ativar/abc123
        // Só um checklist fica ativo por vez: ativar este agenda o fim do atual e cancela outro agendamento.
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Ativar(string id)
        {
            var agora = DateTime.UtcNow;
            var inicio = _vigencia.InicioDeVigenciaUtc();
            var todos = await _checklists.ListarAsync();

            var alvo = todos.FirstOrDefault(c => c.Id == id);
            if (alvo.Dados == null) return NotFound();

            var situacaoAlvo = SituacaoChecklist.De(alvo.Dados, agora);

            var batch = _db.StartBatch();

            if (situacaoAlvo == SituacaoChecklist.Ativo)
            {
                // Já está ativo: só cancela uma saída que estivesse agendada
                alvo.Dados.AtivoAte = null;
            }
            else
            {
                alvo.Dados.AtivoDesde = Timestamp.FromDateTime(inicio);
                alvo.Dados.AtivoAte = null;
            }
            batch.Set(Colecao.Document(alvo.Id), alvo.Dados);

            foreach (var outro in todos.Where(c => c.Id != id))
            {
                var situacao = SituacaoChecklist.De(outro.Dados, agora);

                if (situacao == SituacaoChecklist.Agendado)
                {
                    outro.Dados.AtivoDesde = null;      // volta a ser rascunho
                    outro.Dados.AtivoAte = null;
                    batch.Set(Colecao.Document(outro.Id), outro.Dados);
                }
                else if (situacao == SituacaoChecklist.Ativo && situacaoAlvo != SituacaoChecklist.Ativo)
                {
                    outro.Dados.AtivoAte = Timestamp.FromDateTime(inicio);   // sai quando o novo começa
                    batch.Set(Colecao.Document(outro.Id), outro.Dados);
                }
            }

            await batch.CommitAsync();
            _cache.Invalidar(Colecoes.ModelosChecklist);

            TempData["Sucesso"] = situacaoAlvo == SituacaoChecklist.Ativo
                ? "Este checklist continua ativo."
                : $"Checklist ativado. Passa a valer {_vigencia.TextoVigencia()}.";
            return RedirectToAction(nameof(Index));
        }

        // POST: ModeloChecklist/CancelarAgendamento/abc123  (o checklist agendado volta a ser rascunho)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CancelarAgendamento(string id)
        {
            var agora = DateTime.UtcNow;
            var todos = await _checklists.ListarAsync();

            var alvo = todos.FirstOrDefault(c => c.Id == id);
            if (alvo.Dados == null) return NotFound();

            if (SituacaoChecklist.De(alvo.Dados, agora) != SituacaoChecklist.Agendado)
            {
                TempData["Erro"] = "Este checklist não está agendado.";
                return RedirectToAction(nameof(Index));
            }

            var batch = _db.StartBatch();
            alvo.Dados.AtivoDesde = null;
            alvo.Dados.AtivoAte = null;
            batch.Set(Colecao.Document(id), alvo.Dados);

            // O checklist que ia sair continua ativo
            foreach (var outro in todos.Where(c => c.Id != id))
            {
                if (SituacaoChecklist.De(outro.Dados, agora) == SituacaoChecklist.Ativo && outro.Dados.AtivoAte != null)
                {
                    outro.Dados.AtivoAte = null;
                    batch.Set(Colecao.Document(outro.Id), outro.Dados);
                }
            }

            await batch.CommitAsync();
            _cache.Invalidar(Colecoes.ModelosChecklist);
            TempData["Sucesso"] = "Agendamento cancelado. O checklist atual continua ativo.";
            return RedirectToAction(nameof(Index));
        }

        // POST: ModeloChecklist/Duplicar/abc123
        // Cria uma NOVA VERSÃO (rascunho) com as mesmas perguntas, para ajustar e ativar depois.
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Duplicar(string id, string? nome, string? versao)
        {
            var origem = await ObterAsync(id);
            if (origem == null) return NotFound();

            var novo = new ModeloChecklist
            {
                Nome = (nome ?? string.Empty).Trim(),
                Versao = (versao ?? string.Empty).Trim(),
                DataCriacao = Timestamp.GetCurrentTimestamp()
            };

            if (string.IsNullOrEmpty(novo.Nome) || string.IsNullOrEmpty(novo.Versao))
            {
                TempData["Erro"] = "Informe o nome e a versão do novo checklist.";
                return RedirectToAction(nameof(Index));
            }

            await ValidarAsync(novo, idAtual: null);
            if (!ModelState.IsValid)
            {
                TempData["Erro"] = "Já existe um checklist com esse nome e versão.";
                return RedirectToAction(nameof(Index));
            }

            var agora = DateTime.UtcNow;

            // Perguntas que continuam no checklist: vínculos ainda abertos, sem saída agendada, de perguntas ativas
            // Perguntas e vínculos vêm do cache (antes: lia a coleção inteira de perguntas)
            var itensAtivos = (await _cache.ObterItensChecklistAsync())
                .Where(i => i.Ativo && !string.IsNullOrEmpty(i.Id))
                .Select(i => i.Id!)
                .ToHashSet();

            var vinculos = (await _cache.ObterChecklistPerguntasAsync())
                .Where(v => v.IdModeloChecklist == id)
                .Where(v => v.VigenteAte == null && itensAtivos.Contains(v.IdItemChecklist))
                .Select(v => v.IdItemChecklist)
                .Distinct()
                .ToList();

            var documento = Colecao.Document();
            var escritas = new List<Action<WriteBatch>>
            {
                b => b.Create(documento, novo)
            };
            foreach (var idItem in vinculos)
            {
                var item = idItem;
                escritas.Add(b => b.Create(_db.Collection(Colecoes.ChecklistPerguntas).Document(), new ChecklistPergunta
                {
                    IdModeloChecklist = documento.Id,
                    IdItemChecklist = item,
                    VigenteDesde = Timestamp.FromDateTime(agora),
                    VigenteAte = null
                }));
            }
            await ExecutarEmLotesAsync(escritas);

            TempData["Sucesso"] = $"Nova versão criada como rascunho, com {vinculos.Count} pergunta(s).";
            return RedirectToAction(nameof(Index));
        }

        // POST: ModeloChecklist/Excluir/abc123
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Excluir(string id)
        {
            var modelo = await ObterAsync(id);
            if (modelo == null) return NotFound();

            var situacao = SituacaoChecklist.De(modelo, DateTime.UtcNow);
            if (situacao == SituacaoChecklist.Ativo || situacao == SituacaoChecklist.Agendado)
            {
                TempData["Erro"] = "Não é possível excluir um checklist ativo ou agendado. Ative outro antes.";
                return RedirectToAction(nameof(Index));
            }

            var inspecoes = await _db.Collection(Colecoes.Inspecoes)
                .WhereEqualTo(nameof(InspecaoISP.IdModeloChecklist), id)
                .Limit(1)
                .GetSnapshotAsync();
            if (inspecoes.Count > 0)
            {
                TempData["Erro"] = "Não é possível excluir: já existem inspeções feitas com este checklist.";
                return RedirectToAction(nameof(Index));
            }

            var vinculos = await _db.Collection(Colecoes.ChecklistPerguntas)
                .WhereEqualTo(nameof(ChecklistPergunta.IdModeloChecklist), id)
                .GetSnapshotAsync();

            var escritas = vinculos.Documents
                .Select(d => (Action<WriteBatch>)(b => b.Delete(d.Reference)))
                .ToList();
            escritas.Add(b => b.Delete(Colecao.Document(id)));
            await ExecutarEmLotesAsync(escritas);

            TempData["Sucesso"] = "Checklist excluído.";
            return RedirectToAction(nameof(Index));
        }

        // ---------- Auxiliares ----------

        private static int OrdemDaSituacao(string situacao) => situacao switch
        {
            SituacaoChecklist.Ativo => 0,
            SituacaoChecklist.Agendado => 1,
            SituacaoChecklist.Rascunho => 2,
            _ => 3
        };

        private async Task<ModeloChecklist?> ObterAsync(string? id)
        {
            if (string.IsNullOrEmpty(id)) return null;

            var snapshot = await Colecao.Document(id).GetSnapshotAsync();
            return snapshot.Exists ? snapshot.ConvertTo<ModeloChecklist>() : null;
        }

        // Nome + versão não podem repetir
        private async Task ValidarAsync(ModeloChecklist modelo, string? idAtual)
        {
            modelo.Nome = (modelo.Nome ?? string.Empty).Trim();
            modelo.Versao = (modelo.Versao ?? string.Empty).Trim();
            if (modelo.Nome.Length == 0 || modelo.Versao.Length == 0) return;

            var existentes = await _checklists.ListarAsync();
            bool repetido = existentes.Any(c =>
                c.Id != idAtual
                && string.Equals(c.Dados.Nome, modelo.Nome, StringComparison.OrdinalIgnoreCase)
                && string.Equals(c.Dados.Versao, modelo.Versao, StringComparison.OrdinalIgnoreCase));

            if (repetido)
                ModelState.AddModelError(nameof(ModeloChecklist.Versao), "Já existe um checklist com esse nome e essa versão.");
        }

        // O Firestore aceita até 500 escritas por lote: divide em lotes menores
        private async Task ExecutarEmLotesAsync(List<Action<WriteBatch>> escritas)
        {
            foreach (var bloco in escritas.Chunk(400))
            {
                var batch = _db.StartBatch();
                foreach (var escrita in bloco) escrita(batch);
                await batch.CommitAsync();
            }

            // Duplicar e Excluir criam/apagam vínculos de perguntas além do checklist
            _cache.Invalidar(Colecoes.ModelosChecklist, Colecoes.ChecklistPerguntas);
        }
    }
}
