using Google.Cloud.Firestore;
using ProjetoISP.Baldan.Models.Checklist;

namespace ProjetoISP.Baldan.Services
{
    /// <summary>Consultas sobre os checklists (qual está ativo, situação de cada um).</summary>
    public class ChecklistService
    {
        private readonly FirestoreCacheService _cache;

        public ChecklistService(FirestoreCacheService cache)
        {
            _cache = cache;
        }

        public Task<List<(string Id, ModeloChecklist Dados)>> ListarAsync() =>
            _cache.ObterModelosChecklistAsync();

        /// <summary>O checklist ativo na data informada (por padrão, agora). Só um fica ativo por vez.</summary>
        public async Task<(string Id, ModeloChecklist Dados)?> ObterAtivoAsync(DateTime? emUtc = null)
        {
            var momento = emUtc ?? DateTime.UtcNow;

            var ativos = (await ListarAsync())
                .Where(c => SituacaoChecklist.De(c.Dados, momento) == SituacaoChecklist.Ativo)
                .OrderByDescending(c => c.Dados.AtivoDesde!.Value.ToDateTime())
                .ToList();

            return ativos.Count == 0 ? null : ativos[0];
        }
    }
}
