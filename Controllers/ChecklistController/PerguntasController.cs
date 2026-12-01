using Google.Cloud.Firestore;
using Microsoft.AspNetCore.Mvc;
using ProjetoISP.Baldan.Models.Checklist;
using ProjetoISP.Baldan.Models.Inspecoes;
using ProjetoISP.Baldan.Services;

namespace ProjetoISP.Baldan.Controllers
{
    /// <summary>
    /// Tela "Perguntas": Checklist > Tópico > Perguntas. As perguntas ficam em um banco, têm um tópico e podem
    /// estar em vários checklists. Em um checklist ATIVO, incluir ou retirar uma pergunta passa a valer na
    /// próxima semana; em checklist rascunho ou agendado (ainda sem uso), vale na hora.
    /// </summary>
    public class PerguntasController : Controller
    {
        private const string TipoRespostaPadrao = "Conformidade";
        private static readonly string[] Ordens = { "recentes", "antigas", "alfabetica" };
        private static readonly string[] Situacoes = { "ativas", "aviso", "semchecklist", "desativadas" };

        private readonly FirestoreDb _db;
        private readonly FirestoreCacheService _cache;
        private readonly RecorrenciaService _recorrencia;
        private readonly VigenciaService _vigencia;
        private readonly ChecklistService _checklists;

        public PerguntasController(
            FirestoreDb db,
            FirestoreCacheService cache,
            RecorrenciaService recorrencia,
            VigenciaService vigencia,
            ChecklistService checklists)
        {
            _db = db;
            _cache = cache;
            _recorrencia = recorrencia;
            _vigencia = vigencia;
            _checklists = checklists;
        }

        private CollectionReference Colecao => _db.Collection(Colecoes.ItensChecklist);
        private CollectionReference Vinculos => _db.Collection(Colecoes.ChecklistPerguntas);

        // GET: Perguntas?idChecklist=abc  (ou idChecklist=todas para o banco inteiro)
        public async Task<IActionResult> Index(
            string? idChecklist, string? ordem, string? situacao, string? idTopico, string? agrupar)
        {
            ordem = ordem != null && Ordens.Contains(ordem) ? ordem : "recentes";
            situacao = situacao != null && Situacoes.Contains(situacao) ? situacao : "ativas";

            var vazio = new PerguntasViewModel
            {
                Ordem = ordem,
                Situacao = situacao,
                IdTopico = idTopico,
                UltimosChecklists = _recorrencia.UltimosChecklists,
                TextoVigencia = _vigencia.TextoVigencia()
            };

            var vm = await FirestoreCotaHelper.ExecutarOuPadraoAsync(async () =>
            {
                var agora = DateTime.UtcNow;

                var itens = await _cache.ObterItensChecklistAsync();

                var topicos = await CarregarTopicosAsync();
                var nomesTopicos = topicos.ToDictionary(t => t.Id!, t => t.Nome);

                // Checklists e a situação de cada um
                var modelos = await _checklists.ListarAsync();
                var situacoes = modelos.ToDictionary(m => m.Id, m => SituacaoChecklist.De(m.Dados, agora));
                var rotulos = modelos.ToDictionary(m => m.Id, m => $"{m.Dados.Nome} v{m.Dados.Versao}");

                // Vínculos ainda não encerrados (vigentes, saindo ou entrando) — via cache
                var vinculosAbertos = (await _cache.ObterChecklistPerguntasAsync())
                    .Where(v => v.VigenteAte == null || v.VigenteAte.Value.ToDateTime() > agora)
                    .Where(v => !string.IsNullOrWhiteSpace(v.IdModeloChecklist))
                    .Where(v => rotulos.ContainsKey(v.IdModeloChecklist))
                    .ToList();

                var vinculosPorItem = vinculosAbertos
                    .GroupBy(v => v.IdItemChecklist)
                    .ToDictionary(
                        g => g.Key,
                        g => g.Select(v => ParaVinculo(v, rotulos[v.IdModeloChecklist], agora))
                              .OrderBy(v => v.NomeChecklist)
                              .ToList());

                var itensAtivos = itens.Where(i => i.Ativo).Select(i => i.Id!).ToHashSet();
                var perguntasPorChecklist = vinculosAbertos
                    .Where(v => itensAtivos.Contains(v.IdItemChecklist))
                    .GroupBy(v => v.IdModeloChecklist)
                    .ToDictionary(g => g.Key, g => g.Select(v => v.IdItemChecklist).Distinct().Count());

                var cartoes = modelos
                    .Select(m => new ChecklistCartao(
                        m.Id, m.Dados.Nome, m.Dados.Versao, situacoes[m.Id],
                        perguntasPorChecklist.TryGetValue(m.Id, out var total) ? total : 0,
                        m.Dados.AtivoDesde?.ToDateTime().ToLocalTime(),
                        m.Dados.AtivoAte?.ToDateTime().ToLocalTime()))
                    .OrderBy(c => OrdemDaSituacao(c.Situacao))
                    .ThenBy(c => c.Nome)
                    .ThenByDescending(c => c.Versao)
                    .ToList();

                // Checklist em exibição: o escolhido; senão o ativo (ou o agendado, ou o primeiro). "todas" = banco.
                string selecionado;
                if (idChecklist == "todas") selecionado = string.Empty;
                else if (!string.IsNullOrEmpty(idChecklist) && situacoes.ContainsKey(idChecklist)) selecionado = idChecklist;
                else selecionado = cartoes.FirstOrDefault()?.Id ?? string.Empty;

                var uso = await _recorrencia.AnalisarPerguntasAsync(itens.Select(i => i.Id!));

                var linhas = itens.Select(i =>
                {
                    var vinculos = vinculosPorItem.TryGetValue(i.Id!, out var lista) ? lista : new List<VinculoPergunta>();
                    var u = uso[i.Id!];

                    // "Em uso": já respondida, ou já valendo em um checklist ativo/encerrado
                    bool emUso = u.TotalRespostas > 0 || vinculos.Any(v =>
                        v.Situacao != "entrando"
                        && situacoes.TryGetValue(v.IdChecklist, out var s)
                        && (s == SituacaoChecklist.Ativo || s == SituacaoChecklist.Encerrado));

                    var topico = nomesTopicos.TryGetValue(i.IdTopico ?? "", out var nome) ? nome : "Sem tópico";
                    return new PerguntaItem(i, topico, vinculos, u.TotalRespostas, u.AvisoNaoAplicavel, emUso);
                }).ToList();

                IEnumerable<PerguntaItem> filtradas = linhas;

                if (selecionado != string.Empty)
                    filtradas = filtradas.Where(l => l.Vinculos.Any(v => v.IdChecklist == selecionado));
                if (!string.IsNullOrEmpty(idTopico))
                    filtradas = filtradas.Where(l => l.Item.IdTopico == idTopico);

                filtradas = situacao switch
                {
                    "desativadas" => filtradas.Where(l => !l.Item.Ativo),
                    "aviso" => filtradas.Where(l => l.Item.Ativo && l.AvisoNaoAplicavel),
                    "semchecklist" => filtradas.Where(l => l.Item.Ativo && l.Vinculos.Count == 0),
                    _ => filtradas.Where(l => l.Item.Ativo)
                };

                filtradas = ordem switch
                {
                    "antigas" => filtradas.OrderBy(l => l.Item.DataCriacao.ToDateTime()),
                    "alfabetica" => filtradas.OrderBy(l => l.Item.DescricaoPergunta),
                    _ => filtradas.OrderByDescending(l => l.Item.DataCriacao.ToDateTime())
                };

                // Com um checklist escolhido, a lista já vem agrupada por tópico (Checklist > Tópico > Perguntas)
                var agrupado = agrupar == "nao" ? null : (agrupar == "topico" || selecionado != string.Empty ? "topico" : null);

                return new PerguntasViewModel
                {
                    Perguntas = filtradas.ToList(),
                    Topicos = topicos,
                    Checklists = modelos
                        .Where(m => SituacaoChecklist.Editavel(situacoes[m.Id]))
                        .OrderBy(m => OrdemDaSituacao(situacoes[m.Id]))
                        .ThenBy(m => m.Dados.Nome)
                        .Select(m => new ChecklistOpcao(m.Id, rotulos[m.Id], situacoes[m.Id]))
                        .ToList(),
                    ChecklistCartoes = cartoes,
                    IdChecklistSelecionado = selecionado,
                    TotalBanco = itens.Count(i => i.Ativo),
                    Ordem = ordem,
                    Situacao = situacao,
                    IdTopico = idTopico,
                    Agrupar = agrupado,
                    ContagemPorTopico = itens
                        .Where(i => i.Ativo && !string.IsNullOrEmpty(i.IdTopico))
                        .GroupBy(i => i.IdTopico!)
                        .ToDictionary(g => g.Key, g => g.Count()),
                    TotalAtivas = itens.Count(i => i.Ativo),
                    TotalDesativadas = itens.Count(i => !i.Ativo),
                    UltimosChecklists = _recorrencia.UltimosChecklists,
                    TextoVigencia = _vigencia.TextoVigencia()
                };
            }, vazio, HttpContext);

            return View(vm);
        }

        // POST: Perguntas/Cadastrar
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Cadastrar(string? descricao, string? idTopico, string[]? idsChecklists)
        {
            descricao = descricao?.Trim();
            if (string.IsNullOrEmpty(descricao))
                return Voltar(erro: "Escreva a pergunta antes de cadastrar.");

            if (string.IsNullOrEmpty(idTopico) || !await TopicoExisteAsync(idTopico))
                return Voltar(erro: "Escolha o tópico da pergunta (ou crie um novo com o botão +).");

            var agora = DateTime.UtcNow;
            var situacoes = await SituacoesAsync(agora);
            var checklists = FiltrarEditaveis(idsChecklists, situacoes);
            var semana = _vigencia.InicioDeVigenciaUtc();

            var item = new ItemChecklist
            {
                DescricaoPergunta = descricao,
                TipoResposta = TipoRespostaPadrao,
                DataCriacao = Timestamp.GetCurrentTimestamp(),
                IdTopico = idTopico,
                Ativo = true,
                Versao = 1
            };

            var batch = _db.StartBatch();
            var documento = Colecao.Document();
            batch.Create(documento, item);
            foreach (var idChecklist in checklists)
            {
                // Checklist ainda sem uso: vale já. Checklist ativo: vale na próxima semana.
                var desde = SituacaoChecklist.AindaNaoEstaValendo(situacoes[idChecklist]) ? agora : semana;
                batch.Create(Vinculos.Document(), new ChecklistPergunta
                {
                    IdModeloChecklist = idChecklist,
                    IdItemChecklist = documento.Id,
                    VigenteDesde = Timestamp.FromDateTime(desde),
                    VigenteAte = null
                });
            }
            await batch.CommitAsync();
            _cache.Invalidar(Colecoes.ItensChecklist, Colecoes.ChecklistPerguntas);

            TempData["Sucesso"] = checklists.Count == 0
                ? "Pergunta cadastrada no banco. Vincule-a a um checklist quando quiser."
                : $"Pergunta cadastrada em {checklists.Count} checklist(s). Em checklist ativo, passa a valer {_vigencia.TextoVigencia()}.";
            return RedirectToAction(nameof(Index), new { idChecklist = checklists.Count == 1 ? checklists.First() : null });
        }

        // POST: Perguntas/Alterar
        // Mudar o TEXTO sobe a versão da pergunta e grava o histórico (as respostas já dadas mantêm o texto original).
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Alterar(
            string id, string? novoTexto, string? motivo, string? idTopico, string[]? idsChecklists, string? idChecklistAtual)
        {
            var item = await ObterAsync(id);
            if (item == null) return NotFound();

            novoTexto = novoTexto?.Trim();
            if (string.IsNullOrEmpty(novoTexto))
                return Voltar(erro: "O texto da pergunta não pode ficar vazio.");

            if (string.IsNullOrEmpty(idTopico) || !await TopicoExisteAsync(idTopico))
                return Voltar(erro: "Escolha o tópico da pergunta.");

            var agora = DateTime.UtcNow;
            var situacoes = await SituacoesAsync(agora);
            var desejados = FiltrarEditaveis(idsChecklists, situacoes);

            // Vínculos com checklists ENCERRADOS não aparecem no formulário: continuam como estão.
            var atuais = await Vinculos
                .WhereEqualTo(nameof(ChecklistPergunta.IdItemChecklist), id)
                .GetSnapshotAsync();
            foreach (var doc in atuais.Documents)
            {
                var atual = doc.ConvertTo<ChecklistPergunta>();
                bool aberto = atual.VigenteAte == null || atual.VigenteAte.Value.ToDateTime() > agora;
                if (aberto && situacoes.TryGetValue(atual.IdModeloChecklist, out var s) && !SituacaoChecklist.Editavel(s))
                    desejados.Add(atual.IdModeloChecklist);
            }

            var batch = _db.StartBatch();

            if (novoTexto != item.DescricaoPergunta)
            {
                batch.Create(_db.Collection(Colecoes.HistoricosPergunta).Document(), new HistoricoPergunta
                {
                    TextoAnterior = item.DescricaoPergunta,
                    NovoTexto = novoTexto,
                    VersaoAnterior = item.Versao,
                    MotivoAlteracao = string.IsNullOrWhiteSpace(motivo) ? null : motivo.Trim(),
                    AlteradoPor = User.Identity?.Name,
                    DataAlteracao = Timestamp.GetCurrentTimestamp(),
                    IdItemChecklist = id
                });

                item.DescricaoPergunta = novoTexto;
                item.Versao += 1;
            }

            item.IdTopico = idTopico;
            batch.Set(Colecao.Document(id), item);

            SincronizarVinculos(batch, id, atuais.Documents, desejados, situacoes, agora, _vigencia.InicioDeVigenciaUtc());
            await batch.CommitAsync();
            _cache.Invalidar(Colecoes.ItensChecklist, Colecoes.ChecklistPerguntas);

            TempData["Sucesso"] = $"Pergunta atualizada. Em checklist ativo, as mudanças de vínculo passam a valer {_vigencia.TextoVigencia()}.";
            return RedirectToAction(nameof(Index), new { idChecklist = idChecklistAtual });
        }

        // POST: Perguntas/Remover
        // Pergunta que já foi respondida (ou já está valendo em um checklist ativo) é DESATIVADA: sai dos checklists
        // na próxima semana e continua no histórico. Pergunta que nunca valeu é excluída de vez.
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Remover(string id)
        {
            var item = await ObterAsync(id);
            if (item == null) return NotFound();

            var agora = DateTime.UtcNow;
            var situacoes = await SituacoesAsync(agora);

            var vinculos = (await Vinculos
                    .WhereEqualTo(nameof(ChecklistPergunta.IdItemChecklist), id)
                    .GetSnapshotAsync()).Documents;

            bool jaValeu = vinculos
                .Select(d => d.ConvertTo<ChecklistPergunta>())
                .Any(v => v.VigenteDesde.ToDateTime() <= agora
                          && situacoes.TryGetValue(v.IdModeloChecklist, out var s)
                          && (s == SituacaoChecklist.Ativo || s == SituacaoChecklist.Encerrado));

            var respostas = await _db.Collection(Colecoes.ResultadosInspecao)
                .WhereEqualTo(nameof(ResultadoInspecao.IdItemChecklist), id)
                .Limit(1)
                .GetSnapshotAsync();

            var batch = _db.StartBatch();

            if (respostas.Count > 0 || jaValeu)
            {
                item.Ativo = false;
                batch.Set(Colecao.Document(id), item);
                SincronizarVinculos(batch, id, vinculos, new HashSet<string>(), situacoes, agora, _vigencia.InicioDeVigenciaUtc());
                await batch.CommitAsync();
                _cache.Invalidar(Colecoes.ItensChecklist, Colecoes.ChecklistPerguntas);
            _cache.Invalidar(Colecoes.ItensChecklist, Colecoes.ChecklistPerguntas);

                TempData["Sucesso"] = $"Pergunta desativada. Ela sai dos checklists ativos {_vigencia.TextoVigencia()} e continua no histórico.";
            }
            else
            {
                foreach (var doc in vinculos) batch.Delete(doc.Reference);

                var historicos = await _db.Collection(Colecoes.HistoricosPergunta)
                    .WhereEqualTo(nameof(HistoricoPergunta.IdItemChecklist), id)
                    .GetSnapshotAsync();
                foreach (var doc in historicos.Documents) batch.Delete(doc.Reference);

                batch.Delete(Colecao.Document(id));
                await batch.CommitAsync();
                _cache.Invalidar(Colecoes.ItensChecklist, Colecoes.ChecklistPerguntas);
            _cache.Invalidar(Colecoes.ItensChecklist, Colecoes.ChecklistPerguntas);

                TempData["Sucesso"] = "Pergunta excluída.";
            }

            return RedirectToAction(nameof(Index));
        }

        // POST: Perguntas/Reativar  (também cancela as saídas que estavam agendadas)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Reativar(string id)
        {
            var item = await ObterAsync(id);
            if (item == null) return NotFound();

            var agora = DateTime.UtcNow;
            item.Ativo = true;

            var batch = _db.StartBatch();
            batch.Set(Colecao.Document(id), item);

            var vinculos = await Vinculos
                .WhereEqualTo(nameof(ChecklistPergunta.IdItemChecklist), id)
                .GetSnapshotAsync();
            foreach (var doc in vinculos.Documents)
            {
                var vinculo = doc.ConvertTo<ChecklistPergunta>();
                if (vinculo.VigenteAte != null && vinculo.VigenteAte.Value.ToDateTime() > agora)
                {
                    vinculo.VigenteAte = null;
                    batch.Set(doc.Reference, vinculo);
                }
            }
            await batch.CommitAsync();
            _cache.Invalidar(Colecoes.ItensChecklist, Colecoes.ChecklistPerguntas);

            TempData["Sucesso"] = "Pergunta reativada.";
            return RedirectToAction(nameof(Index), new { situacao = "desativadas", idChecklist = "todas" });
        }

        // POST: Perguntas/CriarTopico   (janela "Adicionar tópico"; devolve o tópico em JSON)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> CriarTopico(string? nome)
        {
            nome = nome?.Trim();
            if (string.IsNullOrEmpty(nome)) return BadRequest("Digite o nome do tópico.");
            if (nome.Length > 60) return BadRequest("O nome do tópico pode ter no máximo 60 caracteres.");

            var existentes = await _db.Collection(Colecoes.Topicos).GetSnapshotAsync();
            var igual = existentes.Documents.FirstOrDefault(d =>
                string.Equals(d.ConvertTo<Topico>().Nome, nome, StringComparison.OrdinalIgnoreCase));

            if (igual != null)
                return Json(new { id = igual.Id, nome = igual.ConvertTo<Topico>().Nome, existente = true });

            var documento = await _db.Collection(Colecoes.Topicos).AddAsync(new Topico { Nome = nome });
            _cache.Invalidar(Colecoes.Topicos);
            return Json(new { id = documento.Id, nome, existente = false });
        }

        // ---------- Auxiliares ----------

        private IActionResult Voltar(string erro)
        {
            TempData["Erro"] = erro;
            return RedirectToAction(nameof(Index));
        }

        private static int OrdemDaSituacao(string situacao) => situacao switch
        {
            SituacaoChecklist.Ativo => 0,
            SituacaoChecklist.Agendado => 1,
            SituacaoChecklist.Rascunho => 2,
            _ => 3
        };

        private async Task<ItemChecklist?> ObterAsync(string? id)
        {
            if (string.IsNullOrEmpty(id)) return null;

            var snapshot = await Colecao.Document(id).GetSnapshotAsync();
            return snapshot.Exists ? snapshot.ConvertTo<ItemChecklist>() : null;
        }

        private static VinculoPergunta ParaVinculo(ChecklistPergunta v, string rotulo, DateTime agora)
        {
            var desde = v.VigenteDesde.ToDateTime();
            DateTime? ate = v.VigenteAte?.ToDateTime();
            var situacao = desde > agora ? "entrando" : ate != null ? "saindo" : "vigente";
            return new VinculoPergunta(v.IdModeloChecklist, rotulo, situacao, desde.ToLocalTime(), ate?.ToLocalTime());
        }

        private async Task<List<Topico>> CarregarTopicosAsync()
        {
            return (await _cache.ObterTopicosAsync())
                .OrderBy(t => t.Nome)
                .ToList();
        }

        private async Task<bool> TopicoExisteAsync(string idTopico)
        {
            var snapshot = await _db.Collection(Colecoes.Topicos).Document(idTopico).GetSnapshotAsync();
            return snapshot.Exists;
        }

        // id do checklist -> situação (Ativo, Agendado, Rascunho, Encerrado)
        private async Task<Dictionary<string, string>> SituacoesAsync(DateTime agora)
        {
            var modelos = await _checklists.ListarAsync();
            return modelos.ToDictionary(m => m.Id, m => SituacaoChecklist.De(m.Dados, agora));
        }

        // Só aceita checklists que existem e que não estão encerrados
        private static HashSet<string> FiltrarEditaveis(string[]? ids, Dictionary<string, string> situacoes)
        {
            if (ids == null || ids.Length == 0) return new HashSet<string>();

            return ids
                .Where(id => situacoes.TryGetValue(id, out var s) && SituacaoChecklist.Editavel(s))
                .ToHashSet();
        }

        // Deixa os vínculos da pergunta iguais à seleção:
        //  - marcado e novo           -> cria (checklist sem uso: vale já; checklist ativo: vale na próxima semana);
        //  - marcado e já existente   -> mantém (e cancela uma saída que estava agendada);
        //  - desmarcado, em checklist sem uso ou que ainda nem começou -> apaga;
        //  - desmarcado, em checklist ativo -> agenda a saída para a próxima semana.
        private void SincronizarVinculos(
            WriteBatch batch, string idItem, IEnumerable<DocumentSnapshot> documentos, HashSet<string> desejados,
            Dictionary<string, string> situacoes, DateTime agoraUtc, DateTime semanaUtc)
        {
            var abertos = new Dictionary<string, (DocumentReference Ref, ChecklistPergunta Dados)>();
            foreach (var doc in documentos)
            {
                var vinculo = doc.ConvertTo<ChecklistPergunta>();
                bool encerrado = vinculo.VigenteAte != null && vinculo.VigenteAte.Value.ToDateTime() <= agoraUtc;
                if (!encerrado) abertos[vinculo.IdModeloChecklist] = (doc.Reference, vinculo);
            }

            foreach (var (idChecklist, aberto) in abertos)
            {
                var situacao = situacoes.TryGetValue(idChecklist, out var s) ? s : SituacaoChecklist.Encerrado;

                if (desejados.Contains(idChecklist))
                {
                    if (aberto.Dados.VigenteAte != null)
                    {
                        aberto.Dados.VigenteAte = null;
                        batch.Set(aberto.Ref, aberto.Dados);
                    }
                }
                else if (aberto.Dados.VigenteDesde.ToDateTime() > agoraUtc || SituacaoChecklist.AindaNaoEstaValendo(situacao))
                {
                    batch.Delete(aberto.Ref);
                }
                else if (aberto.Dados.VigenteAte == null)
                {
                    aberto.Dados.VigenteAte = Timestamp.FromDateTime(semanaUtc);
                    batch.Set(aberto.Ref, aberto.Dados);
                }
            }

            foreach (var idChecklist in desejados.Where(c => !abertos.ContainsKey(c)))
            {
                var desde = situacoes.TryGetValue(idChecklist, out var s) && SituacaoChecklist.AindaNaoEstaValendo(s)
                    ? agoraUtc
                    : semanaUtc;

                batch.Create(Vinculos.Document(), new ChecklistPergunta
                {
                    IdModeloChecklist = idChecklist,
                    IdItemChecklist = idItem,
                    VigenteDesde = Timestamp.FromDateTime(desde),
                    VigenteAte = null
                });
            }
        }
    }
}
