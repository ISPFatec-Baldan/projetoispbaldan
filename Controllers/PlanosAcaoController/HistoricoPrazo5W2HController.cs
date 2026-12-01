using Google.Cloud.Firestore;
using Microsoft.AspNetCore.Mvc;
using ProjetoISP.Baldan.Models.PlanosAcao;
using ProjetoISP.Baldan.Services;

namespace ProjetoISP.Baldan.Controllers
{
    /// <summary>
    /// Somente leitura. Os registros de histórico são criados automaticamente pelo
    /// PlanoAcao5W2HController quando o prazo de um plano é alterado.
    /// </summary>
    public class HistoricoPrazo5W2HController : Controller
    {
        private readonly FirestoreDb _db;
        private readonly FirestoreCacheService _cache;

        public HistoricoPrazo5W2HController(FirestoreDb db, FirestoreCacheService cache)
        {
            _db = db;
            _cache = cache;
        }

        private CollectionReference Colecao => _db.Collection(Colecoes.HistoricosPrazo);

        // GET: HistoricoPrazo5W2H  (opcional: ?idPlanoAcao=abc123 para ver o histórico de um plano)
        public async Task<IActionResult> Index(string? idPlanoAcao)
        {
            var (historicos, descricoesPlanos) = await FirestoreCotaHelper.ExecutarOuPadraoAsync(async () =>
            {
                Query consulta = Colecao;
                if (!string.IsNullOrEmpty(idPlanoAcao))
                    consulta = consulta.WhereEqualTo(nameof(HistoricoPrazo5W2H.IdPlanoAcao), idPlanoAcao);

                var snapshot = await consulta.GetSnapshotAsync();
                var lista = snapshot.Documents
                    .Select(d => d.ConvertTo<HistoricoPrazo5W2H>())
                    .OrderByDescending(h => h.DataAlteracao.ToDateTime())
                    .ToList();

                var descricoes = await DescricoesPlanosAsync();
                return (lista, descricoes);
            }, (new List<HistoricoPrazo5W2H>(), new Dictionary<string, string>()), HttpContext);

            ViewBag.IdPlanoAcao = idPlanoAcao;
            ViewBag.DescricoesPlanos = descricoesPlanos;
            return View(historicos);
        }

        // GET: HistoricoPrazo5W2H/Details/abc123
        public async Task<IActionResult> Details(string id)
        {
            if (string.IsNullOrEmpty(id)) return NotFound();

            var snapshot = await Colecao.Document(id).GetSnapshotAsync();
            if (!snapshot.Exists) return NotFound();

            var historico = snapshot.ConvertTo<HistoricoPrazo5W2H>();
            ViewBag.DescricoesPlanos = await DescricoesPlanosAsync();
            return View(historico);
        }

        // ---------- Auxiliares ----------

        private async Task<Dictionary<string, string>> DescricoesPlanosAsync()
        {
            // Planos vêm do cache (antes: lia todos os planos a cada abertura do histórico)
            var planos = await _cache.ObterPlanosAsync();
            return planos
                .Where(p => !string.IsNullOrEmpty(p.Id))
                .ToDictionary(p => p.Id!, p => p.DescricaoDesvio);
        }
    }
}