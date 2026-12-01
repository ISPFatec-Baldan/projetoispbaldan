using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using ProjetoISP.Baldan.Services;

namespace ProjetoISP.Baldan.Filters
{
    /// <summary>
    /// Rede de segurança global: caso alguma action (ex.: Details, Edit, POST) dispare
    /// RpcException(ResourceExhausted) sem tratamento específico, evita a tela de erro.
    /// </summary>
    public class FirestoreCotaExceptionFilter : IExceptionFilter
    {
        private readonly ILogger<FirestoreCotaExceptionFilter> _logger;
        private readonly ITempDataDictionaryFactory _tempDataFactory;

        public FirestoreCotaExceptionFilter(
            ILogger<FirestoreCotaExceptionFilter> logger,
            ITempDataDictionaryFactory tempDataFactory)
        {
            _logger = logger;
            _tempDataFactory = tempDataFactory;
        }

        public void OnException(ExceptionContext context)
        {
            if (!context.Exception.EhCotaExcedida())
                return;

            _logger.LogWarning(context.Exception,
                "Cota do Firebase (Firestore) excedida ao processar {Path}.",
                context.HttpContext.Request.Path);

            var ehAjax = string.Equals(
                context.HttpContext.Request.Headers["X-Requested-With"],
                "XMLHttpRequest",
                StringComparison.OrdinalIgnoreCase)
                || context.HttpContext.Request.Headers.Accept
                    .Any(a => a != null && a.Contains("application/json", StringComparison.OrdinalIgnoreCase));

            if (ehAjax)
            {
                context.Result = new JsonResult(new
                {
                    erro = FirestoreCotaHelper.MensagemPadrao,
                    cotaExcedida = true
                })
                {
                    StatusCode = StatusCodes.Status503ServiceUnavailable
                };
                context.ExceptionHandled = true;
                return;
            }

            var tempData = _tempDataFactory.GetTempData(context.HttpContext);
            tempData[FirestoreCotaHelper.ChaveTempData] = FirestoreCotaHelper.MensagemPadrao;

            var controller = context.RouteData.Values["controller"]?.ToString();
            var action = context.RouteData.Values["action"]?.ToString();

            // Redireciona para a listagem do mesmo controller (ou Home/Index se já estava no Index)
            if (!string.IsNullOrEmpty(controller) && !string.Equals(action, "Index", StringComparison.OrdinalIgnoreCase))
            {
                context.Result = new RedirectToActionResult("Index", controller, null);
            }
            else
            {
                context.Result = new RedirectToActionResult("Index", "Home", null);
            }

            context.ExceptionHandled = true;
        }
    }
}
