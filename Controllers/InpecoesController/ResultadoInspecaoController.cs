using Microsoft.AspNetCore.Mvc;

namespace ProjetoISP.Baldan.Controllers
{
    /// <summary>
    /// As respostas aparecem dentro de cada inspeção (tela Inspeções). Este endereço continua existindo
    /// para os links do painel. A regra de gravar respostas fica no RespostaService (usada também pelo celular).
    /// </summary>
    public class ResultadoInspecaoController : Controller
    {
        public IActionResult Index(string? idInspecao) =>
            string.IsNullOrEmpty(idInspecao)
                ? RedirectToAction("Index", "InspecoesISP", new { ncs = true, periodo = "todas" })
                : RedirectToAction("Details", "InspecoesISP", new { id = idInspecao });
    }
}
