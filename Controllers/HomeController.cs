using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using ProjetoISP.Baldan.Models;
using ProjetoISP.Baldan.Services;

namespace ProjetoISP.Baldan.Controllers
{
    public class HomeController : Controller
    {
        private readonly ILogger<HomeController> _logger;
        private readonly PainelService _painel;
        private readonly RecorrenciaService _recorrencia;

        public HomeController(
            ILogger<HomeController> logger, PainelService painel, RecorrenciaService recorrencia)
        {
            _logger = logger;
            _painel = painel;
            _recorrencia = recorrencia;
        }

        // Tela inicial (painel)
        public async Task<IActionResult> Index()
        {
            // O painel vem do cache (ver PainelService.ObterAsync): abrir a tela inicial de novo não lê o Firestore.
            var vm = await FirestoreCotaHelper.ExecutarOuPadraoAsync(
                () => _painel.ObterAsync(), DashboardViewModel.Exemplo(), HttpContext);
            return View(vm);
        }

        // GET: /Home/Recorrencias?de=2026-11-01&ate=2026-11-30&idSetor=abc123
        // Alimenta o quadro "Recorrências registradas" (filtros por período e por setor).
        [HttpGet]
        public async Task<IActionResult> Recorrencias(DateTime? de, DateTime? ate, string? idSetor)
        {
            // As datas chegam como dia inteiro (hora local); "ate" vale até o fim do dia.
            DateTime? deUtc = de.HasValue
                ? DateTime.SpecifyKind(de.Value.Date, DateTimeKind.Local).ToUniversalTime()
                : null;
            DateTime? ateUtc = ate.HasValue
                ? DateTime.SpecifyKind(ate.Value.Date.AddDays(1), DateTimeKind.Local).ToUniversalTime()
                : null;

            if (deUtc.HasValue && ateUtc.HasValue && deUtc >= ateUtc)
                return BadRequest("A data inicial não pode ser maior que a data final.");

            List<Reincidencia> lista;
            try
            {
                lista = await _recorrencia.ListarReincidenciasAsync(deUtc, ateUtc, idSetor);
            }
            catch (Exception ex) when (ex.EhCotaExcedida())
            {
                return Json(new { total = 0, itens = Array.Empty<object>(), cotaExcedida = true });
            }

            return Json(new
            {
                total = lista.Count,
                itens = lista.Select(r => new
                {
                    setor = r.NomeSetor,
                    pergunta = r.Pergunta,
                    seguidas = r.OcorrenciasSeguidas,
                    ultima = r.UltimaOcorrencia.ToLocalTime().ToString("dd/MM/yyyy")
                })
            });
        }

        public IActionResult Privacy()
        {
            return View();
        }

        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        public IActionResult Error()
        {
            return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
        }
    }
}
