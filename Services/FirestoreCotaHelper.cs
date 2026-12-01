using Grpc.Core;
using Microsoft.AspNetCore.Http;

namespace ProjetoISP.Baldan.Services
{
    /// <summary>
    /// Identifica erros de cota excedida no Firestore (gRPC ResourceExhausted)
    /// e permite que as telas carreguem sem dados quando a cota acaba.
    /// </summary>
    public static class FirestoreCotaHelper
    {
        public const string ChaveHttpContext = "CotaFirebaseExcedida";
        public const string ChaveTempData = "ErroCotaFirebase";
        public const string MensagemPadrao =
            "Limite de cota do Firebase excedido no momento. A página foi carregada sem os dados do banco.";

        /// <summary>
        /// Verifica se a exceção (ou alguma exceção interna) é um RpcException com StatusCode.ResourceExhausted.
        /// </summary>
        public static bool EhCotaExcedida(this Exception? ex)
        {
            while (ex != null)
            {
                if (ex is RpcException rpc && rpc.StatusCode == StatusCode.ResourceExhausted)
                    return true;

                if (ex is AggregateException agg)
                {
                    foreach (var inner in agg.Flatten().InnerExceptions)
                    {
                        if (inner.EhCotaExcedida())
                            return true;
                    }
                    return false;
                }

                ex = ex.InnerException;
            }

            return false;
        }

        public static void MarcarCotaExcedida(HttpContext? httpContext)
        {
            if (httpContext != null)
                httpContext.Items[ChaveHttpContext] = true;
        }

        public static async Task<T> ExecutarOuPadraoAsync<T>(
            Func<Task<T>> acao, T padrao, HttpContext? httpContext = null)
        {
            try
            {
                return await acao();
            }
            catch (Exception ex) when (ex.EhCotaExcedida())
            {
                MarcarCotaExcedida(httpContext);
                return padrao;
            }
        }

        public static async Task<bool> ExecutarOuIgnorarAsync(
            Func<Task> acao, HttpContext? httpContext = null)
        {
            try
            {
                await acao();
                return true;
            }
            catch (Exception ex) when (ex.EhCotaExcedida())
            {
                MarcarCotaExcedida(httpContext);
                return false;
            }
        }
    }
}
