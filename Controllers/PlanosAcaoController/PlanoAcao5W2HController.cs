using System.Globalization;
using Google.Cloud.Firestore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using ProjetoISP.Baldan.Models.Acesso;
using ProjetoISP.Baldan.Models.Inspecoes;
using ProjetoISP.Baldan.Models.PlanosAcao;
using ProjetoISP.Baldan.Models.Setores;
using ProjetoISP.Baldan.Services;

namespace ProjetoISP.Baldan.Controllers
{
    /// <summary>
    /// Gestão dos planos de ação. Fluxo: não conformidade -> plano (Pendente) -> análise:
    /// Aprovar (Em execução) ou Solicitar ajuste (Em ajuste) -> Concluir.
    /// </summary>
    public class PlanoAcao5W2HController : Controller
    {
        private readonly FirestoreDb _db;

        public PlanoAcao5W2HController(FirestoreDb db)
        {
            _db = db;
        }

        private CollectionReference Colecao => _db.Collection(Colecoes.PlanosAcao);

        // ------------------------------------------------------------------
        // Lista (abas Pendentes / Em execução / Em ajuste / Concluídos)
        // GET: PlanoAcao5W2H?situacao=pendentes&busca=fundição
        // ------------------------------------------------------------------
        public async Task<IActionResult> Index(string? situacao, string? busca)
        {
            situacao = situacao != null && StatusPlano.PorSituacao.ContainsKey(situacao) ? situacao : "pendentes";
            busca = busca?.Trim();

            var vazio = new PlanosIndexViewModel
            {
                Situacao = situacao,
                Busca = busca,
                Contagens = StatusPlano.PorSituacao.ToDictionary(p => p.Key, _ => 0)
            };

            var vm = await FirestoreCotaHelper.ExecutarOuPadraoAsync(async () =>
            {
                var planos = (await Colecao.GetSnapshotAsync()).Documents
                    .Select(d => d.ConvertTo<PlanoAcao5W2H>())
                    .ToList();

                var setoresPorPlano = await SetoresPorPlanoAsync(planos);
                var usuarios = await NomesUsuariosAsync();
                var hoje = DateTime.Today;

                var contagens = StatusPlano.PorSituacao.ToDictionary(
                    p => p.Key, p => planos.Count(x => x.Status == p.Value));

                var statusDaAba = StatusPlano.PorSituacao[situacao];
                var cartoes = planos
                    .Where(p => p.Status == statusDaAba)
                    .Select(p => new CartaoPlano(
                        p,
                        setoresPorPlano.TryGetValue(p.Id!, out var setor) ? setor : "—",
                        usuarios.TryGetValue(p.IdResponsavelUsuario ?? "", out var resp) ? resp : "—",
                        p.Status != StatusPlano.Concluido && p.Prazo.ToDateTime().Date < hoje))
                    .ToList();

                // Busca por setor, responsável, data (dd/MM/aaaa ou aaaa-MM-dd) ou nome do plano
                if (!string.IsNullOrEmpty(busca))
                {
                    var termo = busca.ToLowerInvariant();
                    cartoes = cartoes.Where(c =>
                        c.Setor.ToLowerInvariant().Contains(termo)
                        || c.Responsavel.ToLowerInvariant().Contains(termo)
                        || c.Plano.DescricaoDesvio.ToLowerInvariant().Contains(termo)
                        || c.Plano.Prazo.ToDateTime().ToString("dd/MM/yyyy").Contains(termo)
                        || c.Plano.Prazo.ToDateTime().ToString("yyyy-MM-dd").Contains(termo))
                        .ToList();
                }

                cartoes = cartoes.OrderBy(c => c.Plano.Prazo.ToDateTime()).ToList();

                // Não conformidades que ainda não viraram plano
                var naoConformes = await _db.Collection(Colecoes.ResultadosInspecao)
                    .WhereEqualTo(nameof(ResultadoInspecao.RespostaColetada), RespostasPadrao.NaoConforme)
                    .GetSnapshotAsync();
                var comPlano = planos.Select(p => p.IdResultadoInspecao).ToHashSet();
                int semPlano = naoConformes.Documents.Count(d => !comPlano.Contains(d.Id));

                return new PlanosIndexViewModel
                {
                    Cartoes = cartoes,
                    Situacao = situacao,
                    Busca = busca,
                    Contagens = contagens,
                    NaoConformidadesSemPlano = semPlano
                };
            }, vazio, HttpContext);

            return View(vm);
        }

        // ------------------------------------------------------------------
        // Detalhe do plano (tela com Aprovar / Solicitar ajuste)
        // GET: PlanoAcao5W2H/Details/abc123
        // ------------------------------------------------------------------
        public async Task<IActionResult> Details(string id)
        {
            var plano = await ObterAsync(id);
            if (plano == null) return NotFound();

            var setores = await SetoresPorPlanoAsync(new[] { plano });
            var usuarios = await NomesUsuariosAsync();

            var historicoSnap = await _db.Collection(Colecoes.HistoricosPrazo)
                .WhereEqualTo(nameof(HistoricoPrazo5W2H.IdPlanoAcao), id)
                .GetSnapshotAsync();

            return View(new PlanoDetalheViewModel
            {
                Plano = plano,
                Setor = setores.TryGetValue(id, out var setor) ? setor : "—",
                Responsavel = usuarios.TryGetValue(plano.IdResponsavelUsuario ?? "", out var resp) ? resp : "—",
                Contexto = await ContextoDoResultadoAsync(plano.IdResultadoInspecao),
                Historico = historicoSnap.Documents
                    .Select(d => d.ConvertTo<HistoricoPrazo5W2H>())
                    .OrderByDescending(h => h.DataAlteracao.ToDateTime())
                    .ToList(),
                Atrasado = plano.Status != StatusPlano.Concluido && plano.Prazo.ToDateTime().Date < DateTime.Today
            });
        }

        // POST: Aprovar  (Pendente -> Em execução)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Aprovar(string id)
        {
            var plano = await ObterAsync(id);
            if (plano == null) return NotFound();

            if (plano.Status != StatusPlano.Pendente)
                return Retorno(id, erro: "Só planos pendentes podem ser aprovados.");

            plano.Status = StatusPlano.EmExecucao;
            plano.DataAnalise = Timestamp.GetCurrentTimestamp();
            plano.AnalisadoPor = User.Identity?.Name;
            await Colecao.Document(id).SetAsync(plano);

            return Retorno(id, sucesso: "Plano aprovado. Ele agora está em execução.");
        }

        // POST: SolicitarAjuste  (Pendente -> Em ajuste, com o motivo)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SolicitarAjuste(string id, string? observacao)
        {
            var plano = await ObterAsync(id);
            if (plano == null) return NotFound();

            if (plano.Status != StatusPlano.Pendente)
                return Retorno(id, erro: "Só planos pendentes podem receber pedido de ajuste.");

            observacao = observacao?.Trim();
            if (string.IsNullOrEmpty(observacao))
                return Retorno(id, erro: "Explique o que precisa ser ajustado.");

            plano.Status = StatusPlano.EmAjuste;
            plano.ObservacaoAnalise = observacao;
            plano.DataAnalise = Timestamp.GetCurrentTimestamp();
            plano.AnalisadoPor = User.Identity?.Name;
            await Colecao.Document(id).SetAsync(plano);

            return Retorno(id, sucesso: "Ajuste solicitado. O plano voltará para análise quando for corrigido.");
        }

        // POST: Concluir  (Em execução -> Concluído)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Concluir(string id)
        {
            var plano = await ObterAsync(id);
            if (plano == null) return NotFound();

            if (plano.Status != StatusPlano.EmExecucao)
                return Retorno(id, erro: "Só planos em execução podem ser concluídos.");

            plano.Status = StatusPlano.Concluido;
            plano.DataConclusao = Timestamp.GetCurrentTimestamp();
            await Colecao.Document(id).SetAsync(plano);

            return Retorno(id, sucesso: "Plano concluído.");
        }

        // POST: AlterarPrazo  (plano em execução; o motivo é obrigatório e fica no histórico)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> AlterarPrazo(string id, DateTime? novoPrazo, string? motivo)
        {
            var plano = await ObterAsync(id);
            if (plano == null) return NotFound();

            if (plano.Status != StatusPlano.EmExecucao)
                return Retorno(id, erro: "O prazo só pode ser alterado em planos em execução.");

            if (novoPrazo == null) return Retorno(id, erro: "Informe o novo prazo.");
            if (novoPrazo.Value.Date < DateTime.Today) return Retorno(id, erro: "O prazo não pode ser anterior a hoje.");
            if (string.IsNullOrWhiteSpace(motivo)) return Retorno(id, erro: "Informe o motivo da alteração do prazo.");

            var prazoNovo = ParaTimestamp(novoPrazo.Value);
            if (plano.Prazo.Equals(prazoNovo)) return Retorno(id, erro: "O novo prazo é igual ao atual.");

            var historico = new HistoricoPrazo5W2H
            {
                PrazoAnterior = plano.Prazo,
                NovoPrazo = prazoNovo,
                MotivoAlteracao = motivo.Trim(),
                DataAlteracao = Timestamp.GetCurrentTimestamp(),
                IdPlanoAcao = id
            };
            plano.Prazo = prazoNovo;

            var batch = _db.StartBatch();
            batch.Set(Colecao.Document(id), plano);
            batch.Create(_db.Collection(Colecoes.HistoricosPrazo).Document(), historico);
            await batch.CommitAsync();

            return Retorno(id, sucesso: "Prazo alterado e registrado no histórico.");
        }

        // ------------------------------------------------------------------
        // Criar plano (vem de uma não conformidade)
        // GET: PlanoAcao5W2H/Create?idResultadoInspecao=abc123
        // ------------------------------------------------------------------
        public async Task<IActionResult> Create(string? idResultadoInspecao)
        {
            var vm = new PlanoFormViewModel { Dados = new PlanoInput { IdResultadoInspecao = idResultadoInspecao } };

            if (!string.IsNullOrEmpty(idResultadoInspecao))
            {
                var problema = await ValidarResultadoAsync(idResultadoInspecao);
                if (problema != null)
                {
                    TempData["Erro"] = problema;
                    return RedirectToAction(nameof(Index));
                }
                vm.Contexto = await ContextoDoResultadoAsync(idResultadoInspecao);
            }

            await CarregarListasAsync(idResultadoInspecao, null);
            return View(vm);
        }

        // POST: PlanoAcao5W2H/Create
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(PlanoInput dados)
        {
            var vm = new PlanoFormViewModel { Dados = dados };

            var resultado = await ValidarFormularioAsync(dados, idAtual: null, exigirPrazoFuturo: true);
            if (!ModelState.IsValid || resultado == null)
            {
                vm.Contexto = await ContextoDoResultadoAsync(dados.IdResultadoInspecao);
                await CarregarListasAsync(dados.IdResultadoInspecao, dados.IdResponsavelUsuario);
                return View(vm);
            }

            var plano = new PlanoAcao5W2H
            {
                DescricaoDesvio = !string.IsNullOrEmpty(resultado.DescricaoPerguntaRegistrada)
                    ? resultado.DescricaoPerguntaRegistrada
                    : "Não conformidade",
                IdResultadoInspecao = dados.IdResultadoInspecao!,
                Status = StatusPlano.Pendente,
                DataCriacao = Timestamp.GetCurrentTimestamp()
            };
            Preencher(plano, dados);

            var documento = await Colecao.AddAsync(plano);
            TempData["Sucesso"] = "Plano criado e enviado para análise.";
            return RedirectToAction(nameof(Details), new { id = documento.Id });
        }

        // ------------------------------------------------------------------
        // Editar plano (só enquanto Pendente ou Em ajuste)
        // ------------------------------------------------------------------
        public async Task<IActionResult> Edit(string id)
        {
            var plano = await ObterAsync(id);
            if (plano == null) return NotFound();

            if (plano.Status != StatusPlano.Pendente && plano.Status != StatusPlano.EmAjuste)
                return Retorno(id, erro: "Só planos pendentes ou em ajuste podem ser editados.");

            var vm = new PlanoFormViewModel
            {
                EhEdicao = true,
                Id = id,
                ObservacaoAnalise = plano.Status == StatusPlano.EmAjuste ? plano.ObservacaoAnalise : null,
                Contexto = await ContextoDoResultadoAsync(plano.IdResultadoInspecao),
                Dados = new PlanoInput
                {
                    IdResultadoInspecao = plano.IdResultadoInspecao,
                    CausaNaoConformidade = plano.CausaNaoConformidade,
                    AcaoCorretiva = plano.AcaoCorretiva,
                    ComoSeraRealizada = plano.ComoSeraRealizada,
                    OndeSeraRealizada = plano.OndeSeraRealizada,
                    Prazo = plano.Prazo.ToDateTime().Date,
                    IdResponsavelUsuario = plano.IdResponsavelUsuario,
                    CustoEstimado = plano.CustoEstimado?.ToString(CultureInfo.InvariantCulture),
                    CustoDetalhe = plano.CustoDetalhe
                }
            };

            await CarregarListasAsync(null, plano.IdResponsavelUsuario);
            return View(vm);
        }

        // POST: PlanoAcao5W2H/Edit/abc123  (plano em ajuste volta a ficar Pendente)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Edit(string id, PlanoInput dados)
        {
            var plano = await ObterAsync(id);
            if (plano == null) return NotFound();

            if (plano.Status != StatusPlano.Pendente && plano.Status != StatusPlano.EmAjuste)
                return Retorno(id, erro: "Só planos pendentes ou em ajuste podem ser editados.");

            dados.IdResultadoInspecao = plano.IdResultadoInspecao;   // o resultado de origem não muda

            var resultado = await ValidarFormularioAsync(dados, idAtual: id, exigirPrazoFuturo: false);
            if (!ModelState.IsValid || resultado == null)
            {
                var vm = new PlanoFormViewModel
                {
                    EhEdicao = true,
                    Id = id,
                    Dados = dados,
                    ObservacaoAnalise = plano.Status == StatusPlano.EmAjuste ? plano.ObservacaoAnalise : null,
                    Contexto = await ContextoDoResultadoAsync(plano.IdResultadoInspecao)
                };
                await CarregarListasAsync(null, dados.IdResponsavelUsuario);
                return View(vm);
            }

            bool reenvio = plano.Status == StatusPlano.EmAjuste;
            Preencher(plano, dados);
            if (reenvio) plano.Status = StatusPlano.Pendente;   // corrigido: volta para análise

            await Colecao.Document(id).SetAsync(plano);

            TempData["Sucesso"] = reenvio ? "Plano corrigido e reenviado para análise." : "Plano atualizado.";
            return RedirectToAction(nameof(Details), new { id });
        }

        // POST: Excluir (só Pendente ou Em ajuste; apaga também o histórico de prazos)
        [HttpPost]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Excluir(string id)
        {
            var plano = await ObterAsync(id);
            if (plano == null) return NotFound();

            if (plano.Status != StatusPlano.Pendente && plano.Status != StatusPlano.EmAjuste)
                return Retorno(id, erro: "Planos em execução ou concluídos não podem ser excluídos.");

            var historicos = await _db.Collection(Colecoes.HistoricosPrazo)
                .WhereEqualTo(nameof(HistoricoPrazo5W2H.IdPlanoAcao), id)
                .GetSnapshotAsync();

            var batch = _db.StartBatch();
            foreach (var doc in historicos.Documents) batch.Delete(doc.Reference);
            batch.Delete(Colecao.Document(id));
            await batch.CommitAsync();

            TempData["Sucesso"] = "Plano excluído.";
            return RedirectToAction(nameof(Index));
        }

        // ---------- Auxiliares ----------

        private IActionResult Retorno(string id, string? sucesso = null, string? erro = null)
        {
            if (sucesso != null) TempData["Sucesso"] = sucesso;
            if (erro != null) TempData["Erro"] = erro;
            return RedirectToAction(nameof(Details), new { id });
        }

        private async Task<PlanoAcao5W2H?> ObterAsync(string? id)
        {
            if (string.IsNullOrEmpty(id)) return null;

            var snapshot = await Colecao.Document(id).GetSnapshotAsync();
            return snapshot.Exists ? snapshot.ConvertTo<PlanoAcao5W2H>() : null;
        }

        // Data escolhida no formulário -> Timestamp (meia-noite UTC, para a data não "andar" com o fuso)
        private static Timestamp ParaTimestamp(DateTime data) =>
            Timestamp.FromDateTime(DateTime.SpecifyKind(data.Date, DateTimeKind.Utc));

        private static void Preencher(PlanoAcao5W2H plano, PlanoInput d)
        {
            plano.CausaNaoConformidade = d.CausaNaoConformidade!.Trim();
            plano.AcaoCorretiva = d.AcaoCorretiva!.Trim();
            plano.ComoSeraRealizada = d.ComoSeraRealizada!.Trim();
            plano.OndeSeraRealizada = d.OndeSeraRealizada!.Trim();
            plano.Prazo = ParaTimestamp(d.Prazo!.Value);
            plano.IdResponsavelUsuario = d.IdResponsavelUsuario!;
            plano.CustoEstimado = ConverterCusto(d.CustoEstimado);
            plano.CustoDetalhe = string.IsNullOrWhiteSpace(d.CustoDetalhe) ? null : d.CustoDetalhe.Trim();
        }

        // Aceita "450.50" (campo numérico do navegador) e "450,50"
        private static double? ConverterCusto(string? texto)
        {
            if (string.IsNullOrWhiteSpace(texto)) return null;
            var normalizado = texto.Trim().Replace(',', '.');
            return double.TryParse(normalizado, NumberStyles.Float, CultureInfo.InvariantCulture, out var valor) ? valor : null;
        }

        // Regras do formulário. Devolve o resultado de origem quando está tudo certo.
        private async Task<ResultadoInspecao?> ValidarFormularioAsync(PlanoInput d, string? idAtual, bool exigirPrazoFuturo)
        {
            void Erro(string campo, string mensagem) => ModelState.AddModelError("Dados." + campo, mensagem);

            if (string.IsNullOrWhiteSpace(d.CausaNaoConformidade)) Erro(nameof(PlanoInput.CausaNaoConformidade), "Informe a causa da não conformidade.");
            if (string.IsNullOrWhiteSpace(d.AcaoCorretiva)) Erro(nameof(PlanoInput.AcaoCorretiva), "Informe o que será feito.");
            if (string.IsNullOrWhiteSpace(d.ComoSeraRealizada)) Erro(nameof(PlanoInput.ComoSeraRealizada), "Informe como a ação será realizada.");
            if (string.IsNullOrWhiteSpace(d.OndeSeraRealizada)) Erro(nameof(PlanoInput.OndeSeraRealizada), "Informe onde a ação será realizada.");

            if (d.Prazo == null) Erro(nameof(PlanoInput.Prazo), "Informe o prazo.");
            else if (exigirPrazoFuturo && d.Prazo.Value.Date < DateTime.Today) Erro(nameof(PlanoInput.Prazo), "O prazo não pode ser anterior a hoje.");

            if (!string.IsNullOrWhiteSpace(d.CustoEstimado))
            {
                var custo = ConverterCusto(d.CustoEstimado);
                if (custo == null || custo < 0) Erro(nameof(PlanoInput.CustoEstimado), "Informe um valor válido (ex.: 450,00).");
            }

            if (string.IsNullOrEmpty(d.IdResponsavelUsuario)) Erro(nameof(PlanoInput.IdResponsavelUsuario), "Escolha o responsável.");
            else
            {
                var usuario = await _db.Collection(Colecoes.Usuarios).Document(d.IdResponsavelUsuario).GetSnapshotAsync();
                if (!usuario.Exists) Erro(nameof(PlanoInput.IdResponsavelUsuario), "Responsável inválido.");
            }

            // O resultado de origem: precisa ser "Não conforme" e ainda sem plano (um resultado gera no máximo um plano)
            if (string.IsNullOrEmpty(d.IdResultadoInspecao))
            {
                Erro(nameof(PlanoInput.IdResultadoInspecao), "Escolha a não conformidade.");
                return null;
            }

            if (idAtual == null)
            {
                var problema = await ValidarResultadoAsync(d.IdResultadoInspecao);
                if (problema != null)
                {
                    Erro(nameof(PlanoInput.IdResultadoInspecao), problema);
                    return null;
                }
            }

            var snapshot = await _db.Collection(Colecoes.ResultadosInspecao).Document(d.IdResultadoInspecao).GetSnapshotAsync();
            return snapshot.Exists ? snapshot.ConvertTo<ResultadoInspecao>() : null;
        }

        // null = pode criar plano para este resultado
        private async Task<string?> ValidarResultadoAsync(string idResultado)
        {
            var snapshot = await _db.Collection(Colecoes.ResultadosInspecao).Document(idResultado).GetSnapshotAsync();
            if (!snapshot.Exists) return "Resultado de inspeção não encontrado.";

            if (snapshot.ConvertTo<ResultadoInspecao>().RespostaColetada != RespostasPadrao.NaoConforme)
                return "Só uma resposta \"Não conforme\" pode gerar plano de ação.";

            var planos = await Colecao
                .WhereEqualTo(nameof(PlanoAcao5W2H.IdResultadoInspecao), idResultado)
                .Limit(1)
                .GetSnapshotAsync();
            return planos.Count > 0 ? "Esta não conformidade já possui um plano de ação." : null;
        }

        private async Task<ContextoNaoConformidade?> ContextoDoResultadoAsync(string? idResultado)
        {
            if (string.IsNullOrEmpty(idResultado)) return null;

            var resultadoSnap = await _db.Collection(Colecoes.ResultadosInspecao).Document(idResultado).GetSnapshotAsync();
            if (!resultadoSnap.Exists) return null;
            var resultado = resultadoSnap.ConvertTo<ResultadoInspecao>();

            string setor = "—", data = "—";
            var inspecaoSnap = await _db.Collection(Colecoes.Inspecoes).Document(resultado.IdInspecao).GetSnapshotAsync();
            if (inspecaoSnap.Exists)
            {
                var inspecao = inspecaoSnap.ConvertTo<InspecaoISP>();
                data = inspecao.DataHoraInicio.ToDateTime().ToLocalTime().ToString("dd/MM/yyyy");

                var setorSnap = await _db.Collection(Colecoes.Setores).Document(inspecao.IdSetor).GetSnapshotAsync();
                if (setorSnap.Exists) setor = setorSnap.ConvertTo<SetorArea>().Nome;
            }

            return new ContextoNaoConformidade(
                idResultado,
                string.IsNullOrEmpty(resultado.DescricaoPerguntaRegistrada) ? "(pergunta)" : resultado.DescricaoPerguntaRegistrada,
                setor, data, resultado.Observacoes, resultado.UrlFotoEvidencia);
        }

        // plano -> nome do setor (via resultado -> inspeção -> setor)
        private async Task<Dictionary<string, string>> SetoresPorPlanoAsync(IEnumerable<PlanoAcao5W2H> planos)
        {
            var lista = planos.ToList();
            var setores = (await _db.Collection(Colecoes.Setores).GetSnapshotAsync()).Documents
                .ToDictionary(d => d.Id, d => d.ConvertTo<SetorArea>().Nome);

            var idsResultados = lista.Select(p => p.IdResultadoInspecao)
                .Where(x => !string.IsNullOrEmpty(x)).Distinct().ToList();
            var docsResultados = await Task.WhenAll(idsResultados.Select(id =>
                _db.Collection(Colecoes.ResultadosInspecao).Document(id).GetSnapshotAsync()));
            var resultados = docsResultados.Where(d => d.Exists)
                .ToDictionary(d => d.Id, d => d.ConvertTo<ResultadoInspecao>());

            var idsInspecoes = resultados.Values.Select(r => r.IdInspecao).Distinct().ToList();
            var docsInspecoes = await Task.WhenAll(idsInspecoes.Select(id =>
                _db.Collection(Colecoes.Inspecoes).Document(id).GetSnapshotAsync()));
            var inspecoes = docsInspecoes.Where(d => d.Exists)
                .ToDictionary(d => d.Id, d => d.ConvertTo<InspecaoISP>());

            var mapa = new Dictionary<string, string>();
            foreach (var plano in lista)
            {
                string nome = "—";
                if (resultados.TryGetValue(plano.IdResultadoInspecao ?? "", out var resultado)
                    && inspecoes.TryGetValue(resultado.IdInspecao, out var inspecao)
                    && setores.TryGetValue(inspecao.IdSetor, out var setor))
                    nome = setor;

                mapa[plano.Id!] = nome;
            }
            return mapa;
        }

        private async Task<Dictionary<string, string>> NomesUsuariosAsync()
        {
            var snapshot = await _db.Collection(Colecoes.Usuarios).GetSnapshotAsync();
            return snapshot.Documents.ToDictionary(d => d.Id, d => d.ConvertTo<Usuario>().Nome);
        }

        // Dropdowns do formulário: responsáveis e (na criação sem origem) não conformidades sem plano
        private async Task CarregarListasAsync(string? idResultado, string? idResponsavel)
        {
            var usuariosSnap = await _db.Collection(Colecoes.Usuarios).GetSnapshotAsync();
            var usuarios = usuariosSnap.Documents
                .Select(d => d.ConvertTo<Usuario>())
                .OrderBy(u => u.Nome)
                .Select(u => new { u.Id, Rotulo = string.IsNullOrWhiteSpace(u.Cargo) ? u.Nome : $"{u.Nome} — {u.Cargo}" })
                .ToList();
            ViewBag.Responsaveis = new SelectList(usuarios, "Id", "Rotulo", idResponsavel);

            if (!string.IsNullOrEmpty(idResultado)) return;

            var planos = (await Colecao.GetSnapshotAsync()).Documents
                .Select(d => d.ConvertTo<PlanoAcao5W2H>().IdResultadoInspecao).ToHashSet();

            var naoConformes = await _db.Collection(Colecoes.ResultadosInspecao)
                .WhereEqualTo(nameof(ResultadoInspecao.RespostaColetada), RespostasPadrao.NaoConforme)
                .GetSnapshotAsync();

            var opcoes = naoConformes.Documents
                .Where(d => !planos.Contains(d.Id))
                .Select(d => new { d.Id, Rotulo = d.ConvertTo<ResultadoInspecao>().DescricaoPerguntaRegistrada ?? "(pergunta)" })
                .ToList();
            ViewBag.Resultados = new SelectList(opcoes, "Id", "Rotulo", idResultado);
        }
    }
}
