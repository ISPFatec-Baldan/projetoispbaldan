using Google.Cloud.Firestore;
using ProjetoISP.Baldan.Models;
using ProjetoISP.Baldan.Models.Checklist;
using ProjetoISP.Baldan.Models.Inspecoes;
using ProjetoISP.Baldan.Models.PlanosAcao;
using ProjetoISP.Baldan.Models.Setores;

namespace ProjetoISP.Baldan.Services
{
    /// <summary>Calcula, a partir do Firestore, os números do painel (tela inicial).</summary>
    public class PainelService
    {
        private readonly FirestoreDb _db;
        private readonly FirestoreCacheService _cache;
        private readonly RecorrenciaService _recorrencia;
        private readonly ChecklistService _checklists;

        public PainelService(
            FirestoreDb db,
            FirestoreCacheService cache,
            RecorrenciaService recorrencia,
            ChecklistService checklists)
        {
            _db = db;
            _cache = cache;
            _recorrencia = recorrencia;
            _checklists = checklists;
        }

        /// <summary>
        /// Painel pronto, vindo do cache (5 min por padrão). O cálculo completo lê várias coleções do Firestore;
        /// com o cache, abrir a tela inicial várias vezes seguidas não gasta cota. O cache é descartado quando
        /// este sistema grava inspeções, respostas, planos, setores, checklists ou perguntas.
        /// O objeto devolvido é compartilhado: a tela só pode LER.
        /// </summary>
        public Task<DashboardViewModel> ObterAsync() =>
            _cache.ObterOuCriarAsync(
                "fs_cache:painel",
                _cache.TtlPainel,
                new[]
                {
                    Colecoes.Inspecoes, Colecoes.ResultadosInspecao, Colecoes.PlanosAcao, Colecoes.Setores,
                    Colecoes.ModelosChecklist, Colecoes.ItensChecklist
                },
                async () =>
                {
                    var vm = new DashboardViewModel();
                    await PreencherAsync(vm);
                    return vm;
                });

        /// <summary>
        /// Preenche com dados reais: checklists por setor, lista de setores do filtro, taxa de conformidade,
        /// inspeções do mês, não conformidades reincidentes e os avisos.
        /// (Planos de ação e o gráfico de status também vêm do Firestore.)
        /// </summary>
        public async Task PreencherAsync(DashboardViewModel vm)
        {
            var agora = DateTime.Now;
            var inicioSemanaLocal = agora.Date.AddDays(-(((int)agora.DayOfWeek + 6) % 7));   // segunda-feira
            var inicioMesLocal = new DateTime(agora.Year, agora.Month, 1);

            var inicioSemana = ParaUtc(inicioSemanaLocal);
            var inicioSemanaAnterior = ParaUtc(inicioSemanaLocal.AddDays(-7));
            var inicioMes = ParaUtc(inicioMesLocal);
            var inicioMesAnterior = ParaUtc(inicioMesLocal.AddMonths(-1));

            // ---------- setores e vínculos com checklists ----------
            var setoresLista = await _cache.ObterSetoresAsync();
            var setores = setoresLista.ToDictionary(s => s.Id!, s => s.Nome);
            vm.SetoresFiltro = setores
                .OrderBy(s => s.Value)
                .Select(s => new SetorOpcao(s.Key, s.Value))
                .ToList();

            // Todos os setores respondem o checklist ativo na semana. Sem checklist ativo, não há setores esperados.
            var checklistAtivo = await _checklists.ObterAtivoAsync(DateTime.UtcNow);
            var setoresEsperados = checklistAtivo == null ? new HashSet<string>() : setores.Keys.ToHashSet();

            // ---------- inspeções (desde o início do mês anterior) ----------
            var inspecoes = (await _cache.ObterInspecoesDesdeAsync(inicioMesAnterior))
                .Where(i => i.Status != StatusInspecao.Cancelada)
                .ToList();

            DateTime Inicio(InspecaoISP i) => i.DataHoraInicio.ToDateTime();

            // REGRA: setor "Em dia" = teve ao menos uma inspeção FINALIZADA na semana atual
            var setoresEmDia = inspecoes
                .Where(i => Inicio(i) >= inicioSemana && i.Status == StatusInspecao.Finalizada)
                .Select(i => i.IdSetor)
                .ToHashSet();

            vm.SetoresSemana = setoresEsperados
                .OrderBy(id => setores[id])
                .Select(id => new SetorStatusItem(setores[id], setoresEmDia.Contains(id)))
                .ToList();
            vm.ChecklistsRealizadosSemana = vm.SetoresSemana.Count(s => s.Ok);

            int inspecoesMes = inspecoes.Count(i => Inicio(i) >= inicioMes);
            int inspecoesMesAnterior = inspecoes.Count(i => Inicio(i) >= inicioMesAnterior && Inicio(i) < inicioMes);
            vm.TotalInspecoesMes = inspecoesMes;
            vm.TendenciaInspecoes = new Tendencia(inspecoesMes - inspecoesMesAnterior, "", true, "mês anterior");

            // ---------- taxa de conformidade ----------
            // REGRA: Conforme ÷ (Conforme + Não conforme). "Não aplicável" fica fora do cálculo.
            var respostasSnap = await _db.Collection(Colecoes.ResultadosInspecao)
                .WhereGreaterThanOrEqualTo(nameof(ResultadoInspecao.DataRegistro), Timestamp.FromDateTime(inicioSemanaAnterior))
                .GetSnapshotAsync();
            var respostas = respostasSnap.Documents.Select(d => d.ConvertTo<ResultadoInspecao>()).ToList();

            decimal? Taxa(IEnumerable<ResultadoInspecao> lista)
            {
                var itens = lista.ToList();
                int conformes = itens.Count(r => r.RespostaColetada == RespostasPadrao.Conforme);
                int naoConformes = itens.Count(r => r.RespostaColetada == RespostasPadrao.NaoConforme);
                int total = conformes + naoConformes;
                return total == 0 ? null : Math.Round(conformes * 100m / total, 1);
            }

            var taxaSemana = Taxa(respostas.Where(r => r.DataRegistro.ToDateTime() >= inicioSemana));
            var taxaAnterior = Taxa(respostas.Where(r =>
            {
                var data = r.DataRegistro.ToDateTime();
                return data >= inicioSemanaAnterior && data < inicioSemana;
            }));

            vm.TaxaConformidadeSemana = taxaSemana;
            vm.TendenciaConformidade = taxaSemana is { } atual && taxaAnterior is { } anterior
                ? new Tendencia(Math.Round(atual - anterior, 1), "pts", true, "semana anterior")
                : null;

            // ---------- reincidências do mês ----------
            var reincidencias = await _recorrencia.ListarReincidenciasAsync(inicioMes, null, null);
            vm.NaoConformidadesReincidentes = reincidencias.Count;
            vm.TendenciaReincidentes = null;

            // ---------- perguntas "não aplicáveis" repetidas ----------
            var itens = await _cache.ObterItensChecklistAsync();
            var idsAtivos = itens
                .Where(i => i.Ativo && !string.IsNullOrEmpty(i.Id))
                .Select(i => i.Id!)
                .ToList();
            var uso = await _recorrencia.AnalisarPerguntasAsync(idsAtivos);
            int perguntasNaoAplicaveis = uso.Values.Count(u => u.AvisoNaoAplicavel);

            // ---------- planos de ação ----------
            var statusDosPlanos = (await _cache.ObterPlanosAsync()).Select(p => p.Status).ToList();
            int ContarPlanos(string status) => statusDosPlanos.Count(x => x == status);

            vm.PlanosPendentesAnalise = ContarPlanos(StatusPlano.Pendente);
            vm.TendenciaPlanos = null;
            vm.PeriodoComparativo = "Situação atual dos planos";
            vm.StatusAcoes = new List<StatusAcaoItem>
            {
                new(StatusPlano.Concluido, ContarPlanos(StatusPlano.Concluido), "#15803D"),
                new(StatusPlano.EmExecucao, ContarPlanos(StatusPlano.EmExecucao), "#0B2A5B"),
                new(StatusPlano.Pendente, ContarPlanos(StatusPlano.Pendente), "#B45309"),
                new(StatusPlano.EmAjuste, ContarPlanos(StatusPlano.EmAjuste), "#B91C1C")
            };
            vm.PlanosEGraficoSaoExemplo = false;

            // ---------- avisos (Atenção necessária) ----------
            var alertas = new List<AlertaItem>();

            if (reincidencias.Count > 0)
            {
                alertas.Add(new AlertaItem(
                    $"{reincidencias.Count} {Plural(reincidencias.Count, "não conformidade reincidente", "não conformidades reincidentes")} no mês",
                    "A mesma pergunta reprovou em inspeções seguidas no mesmo setor.",
                    "perigo", "ResultadoInspecao"));
            }

            var pendentes = vm.SetoresSemana.Where(s => !s.Ok).Select(s => s.Nome).ToList();
            if (pendentes.Count > 0)
            {
                var detalhe = pendentes.Count <= 4
                    ? string.Join(", ", pendentes)
                    : $"{string.Join(", ", pendentes.Take(4))} e mais {pendentes.Count - 4}";

                alertas.Add(new AlertaItem(
                    $"{pendentes.Count} {Plural(pendentes.Count, "setor sem checklist finalizado", "setores sem checklist finalizado")} nesta semana",
                    detalhe, "alerta", "InspecoesISP"));
            }

            if (perguntasNaoAplicaveis > 0)
            {
                alertas.Add(new AlertaItem(
                    $"{perguntasNaoAplicaveis} {Plural(perguntasNaoAplicaveis, "pergunta", "perguntas")} não aplicável(is) nos últimos {_recorrencia.UltimosChecklists} checklists",
                    "Considere revisar ou desativar.", "alerta", "ModeloChecklist"));
            }

            if (vm.PlanosPendentesAnalise > 0)
            {
                alertas.Add(new AlertaItem(
                    $"{vm.PlanosPendentesAnalise} {Plural(vm.PlanosPendentesAnalise, "plano de ação aguardando análise", "planos de ação aguardando análise")}",
                    "Aprove ou solicite ajuste.", "alerta", "PlanoAcao5W2H"));
            }

            vm.Alertas = alertas;
        }

        private static DateTime ParaUtc(DateTime local) =>
            DateTime.SpecifyKind(local, DateTimeKind.Local).ToUniversalTime();

        private static string Plural(int quantidade, string singular, string plural) =>
            quantidade == 1 ? singular : plural;
    }
}
