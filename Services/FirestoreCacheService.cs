using System.Collections.Concurrent;
using Google.Cloud.Firestore;
using Microsoft.Extensions.Caching.Memory;
using ProjetoISP.Baldan.Models.Acesso;
using ProjetoISP.Baldan.Models.Checklist;
using ProjetoISP.Baldan.Models.Setores;

namespace ProjetoISP.Baldan.Services
{
    /// <summary>
    /// Cache em memória para coleções de catálogo/configuração de baixa alteração
    /// (Unidades, Setores, Tópicos, Usuários, Checklists, Perguntas e Vínculos).
    /// Evita leituras repetidas a cada requisição e reduz drasticamente o consumo de cota do Firestore.
    /// </summary>
    public class FirestoreCacheService
    {
        private static readonly TimeSpan TtlCatalogo = TimeSpan.FromMinutes(5);

        private readonly FirestoreDb _db;
        private readonly IMemoryCache _cache;
        private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new();

        public FirestoreCacheService(FirestoreDb db, IMemoryCache cache)
        {
            _db = db;
            _cache = cache;
        }

        public Task<List<Unidade>> ObterUnidadesAsync() =>
            ObterColecaoAsync(Colecoes.Unidades, d => d.ConvertTo<Unidade>());

        public Task<List<SetorArea>> ObterSetoresAsync() =>
            ObterColecaoAsync(Colecoes.Setores, d => d.ConvertTo<SetorArea>());

        public Task<List<Topico>> ObterTopicosAsync() =>
            ObterColecaoAsync(Colecoes.Topicos, d => d.ConvertTo<Topico>());

        public Task<List<Usuario>> ObterUsuariosAsync() =>
            ObterColecaoAsync(Colecoes.Usuarios, d => d.ConvertTo<Usuario>());

        public Task<List<ItemChecklist>> ObterItensChecklistAsync() =>
            ObterColecaoAsync(Colecoes.ItensChecklist, d => d.ConvertTo<ItemChecklist>());

        public Task<List<ChecklistPergunta>> ObterChecklistPerguntasAsync() =>
            ObterColecaoAsync(Colecoes.ChecklistPerguntas, d => d.ConvertTo<ChecklistPergunta>());

        public Task<List<(string Id, ModeloChecklist Dados)>> ObterModelosChecklistAsync() =>
            ObterColecaoAsync(Colecoes.ModelosChecklist, d => (Id: d.Id, Dados: d.ConvertTo<ModeloChecklist>()));

        /// <summary>
        /// Remove uma coleção do cache após criação, edição ou exclusão.
        /// </summary>
        public void Invalidar(params string[] colecoes)
        {
            foreach (var colecao in colecoes)
                _cache.Remove(Chave(colecao));
        }

        private async Task<List<T>> ObterColecaoAsync<T>(string colecao, Func<DocumentSnapshot, T> conversor)
        {
            var chave = Chave(colecao);
            if (_cache.TryGetValue(chave, out List<T>? emCache) && emCache != null)
                return emCache;

            var semaforo = _locks.GetOrAdd(chave, _ => new SemaphoreSlim(1, 1));
            await semaforo.WaitAsync();
            try
            {
                if (_cache.TryGetValue(chave, out emCache) && emCache != null)
                    return emCache;

                var snapshot = await _db.Collection(colecao).GetSnapshotAsync();
                var lista = snapshot.Documents.Select(conversor).ToList();

                _cache.Set(chave, lista, new MemoryCacheEntryOptions
                {
                    AbsoluteExpirationRelativeToNow = TtlCatalogo
                });

                return lista;
            }
            finally
            {
                semaforo.Release();
            }
        }

        private static string Chave(string colecao) => $"fs_cache:{colecao}";
    }
}
