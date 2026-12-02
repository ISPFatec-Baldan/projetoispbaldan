using Google.Cloud.Firestore;
using ProjetoISP.Baldan.Models.Checklist;
using ProjetoISP.Baldan.Models.Inspecoes;

namespace ProjetoISP.Baldan.Services
{
    public record ResultadoRegistro(bool Sucesso, string? Erro, string? IdResultado);

    public record RespostaLoteItem(
        string IdItem,
        string Resposta,
        string? Observacoes,
        string? UrlFoto,
        string? FotoCaminho);

    public record ResultadoLote(bool Sucesso, string? Erro);

    /// <summary>
    /// Regra única para registrar a resposta de uma pergunta em uma inspeção.
    /// Hoje é usada pela tela de Inspeção; o aplicativo do celular usará a mesma regra.
    /// </summary>
    public class RespostaService
    {
        private readonly FirestoreDb _db;
        private readonly FirestoreCacheService _cache;

        public RespostaService(FirestoreDb db, FirestoreCacheService cache)
        {
            _db = db;
            _cache = cache;
        }

        public async Task<ResultadoRegistro> RegistrarAsync(
            string? idInspecao, string? idItem, string? resposta,
            string? observacoes, string? urlFoto, string? fotoCaminho)
        {
            static ResultadoRegistro Erro(string mensagem) => new(false, mensagem, null);

            if (string.IsNullOrEmpty(resposta) || !RespostasPadrao.Todas.Contains(resposta))
                return Erro("Escolha a resposta: Conforme, Não conforme ou Não aplicável.");

            if (string.IsNullOrEmpty(idInspecao) || string.IsNullOrEmpty(idItem))
                return Erro("Inspeção ou pergunta não informada.");

            var inspecaoSnap = await _db.Collection(Colecoes.Inspecoes).Document(idInspecao).GetSnapshotAsync();
            if (!inspecaoSnap.Exists) return Erro("Inspeção não encontrada.");
            var inspecao = inspecaoSnap.ConvertTo<InspecaoISP>();

            if (inspecao.Status != StatusInspecao.EmAndamento)
                return Erro("Só é possível responder inspeções em andamento.");

            // Pergunta e vínculos com checklists vêm do cache (catálogo): não custam leitura a cada resposta.
            var item = (await _cache.ObterItensChecklistAsync()).FirstOrDefault(i => i.Id == idItem);
            if (item == null) return Erro("Pergunta não encontrada.");

            // A pergunta precisa estar no checklist da inspeção na data em que a inspeção começou
            var inicio = inspecao.DataHoraInicio.ToDateTime();
            bool noChecklist = (await _cache.ObterChecklistPerguntasAsync())
                .Any(v => v.IdItemChecklist == idItem
                          && v.IdModeloChecklist == inspecao.IdModeloChecklist
                          && VigenciaService.Vigente(v, inicio));
            if (!noChecklist) return Erro("Esta pergunta não faz parte do checklist desta inspeção.");

            // Cada pergunta é respondida uma vez por inspeção (lê no máximo 1 documento: antes lia todas as respostas da inspeção)
            var jaRespondida = await _db.Collection(Colecoes.ResultadosInspecao)
                .WhereEqualTo(nameof(ResultadoInspecao.IdInspecao), idInspecao)
                .WhereEqualTo(nameof(ResultadoInspecao.IdItemChecklist), idItem)
                .Limit(1)
                .GetSnapshotAsync();
            if (jaRespondida.Count > 0)
                return Erro("Esta pergunta já foi respondida nesta inspeção.");

            // Não conformidade exige a foto, tirada na hora
            urlFoto = urlFoto?.Trim();
            fotoCaminho = fotoCaminho?.Trim();
            if (resposta == RespostasPadrao.NaoConforme)
            {
                if (string.IsNullOrEmpty(urlFoto) && string.IsNullOrEmpty(fotoCaminho))
                    return Erro("Toda não conformidade exige uma foto (tirada na hora).");
            }

            if (!string.IsNullOrEmpty(urlFoto)
                && !(Uri.TryCreate(urlFoto, UriKind.Absolute, out var uri)
                     && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)))
                return Erro("O link da foto precisa começar com http:// ou https://.");

            var resultado = new ResultadoInspecao
            {
                RespostaColetada = resposta,
                Observacoes = string.IsNullOrWhiteSpace(observacoes) ? null : observacoes.Trim(),
                UrlFotoEvidencia = string.IsNullOrEmpty(urlFoto) ? null : urlFoto,
                FotoCaminho = string.IsNullOrEmpty(fotoCaminho) ? null : fotoCaminho,
                // A resposta fica presa ao texto e à versão da pergunta do momento
                DescricaoPerguntaRegistrada = item.DescricaoPergunta,
                VersaoPergunta = item.Versao,
                DataRegistro = Timestamp.GetCurrentTimestamp(),
                IdInspecao = idInspecao,
                IdItemChecklist = idItem
            };

            var documento = await _db.Collection(Colecoes.ResultadosInspecao).AddAsync(resultado);

            // Descarta o que foi calculado com as respostas antigas (painel, não conformidades, resumo da inspeção)
            _cache.Invalidar(Colecoes.ResultadosInspecao);
            _cache.InvalidarResumoInspecao(idInspecao);

            return new ResultadoRegistro(true, null, documento.Id);
        }

        /// <summary>
        /// Registra todas as respostas de uma inspeção em lote e a finaliza em uma única operação.
        /// Usado pelo formulário estilo Google Forms ao clicar em "Finalizar inspeção".
        /// </summary>
        public async Task<ResultadoLote> RegistrarLoteEFinalizarAsync(
            string idInspecao,
            InspecaoISP inspecao,
            IReadOnlyList<RespostaLoteItem> itensEnviados)
        {
            static ResultadoLote Erro(string msg) => new(false, msg);

            if (inspecao.Status != StatusInspecao.EmAndamento)
                return Erro("Só inspeções em andamento podem ser finalizadas.");

            var inicio = inspecao.DataHoraInicio.ToDateTime();

            // Perguntas vigentes do checklist na data em que a inspeção começou (via cache)
            var idsDoChecklist = (await _cache.ObterChecklistPerguntasAsync())
                .Where(v => v.IdModeloChecklist == inspecao.IdModeloChecklist && VigenciaService.Vigente(v, inicio))
                .Select(v => v.IdItemChecklist)
                .Distinct()
                .ToHashSet();

            var itensPorId = (await _cache.ObterItensChecklistAsync())
                .Where(i => !string.IsNullOrEmpty(i.Id))
                .ToDictionary(i => i.Id!, i => i);

            // Respostas já gravadas anteriormente no Firestore (caso existam)
            var jaGravadasSnap = await _db.Collection(Colecoes.ResultadosInspecao)
                .WhereEqualTo(nameof(ResultadoInspecao.IdInspecao), idInspecao)
                .GetSnapshotAsync();
            var jaGravadas = jaGravadasSnap.Documents
                .ToDictionary(d => d.ConvertTo<ResultadoInspecao>().IdItemChecklist, d => d.Reference);

            var enviadosPorItem = itensEnviados
                .Where(x => !string.IsNullOrWhiteSpace(x.IdItem))
                .GroupBy(x => x.IdItem)
                .ToDictionary(g => g.Key, g => g.Last());

            // Garante que todas as perguntas do checklist tenham resposta (ou já gravada ou enviada agora)
            int faltantes = idsDoChecklist.Count(idItem =>
                !jaGravadas.ContainsKey(idItem) && !enviadosPorItem.ContainsKey(idItem));
            if (faltantes > 0)
                return Erro($"Faltam {faltantes} pergunta(s) para finalizar a inspeção.");

            var operacoes = new List<Action<WriteBatch>>();
            var agora = Timestamp.GetCurrentTimestamp();

            foreach (var (idItem, itemEnv) in enviadosPorItem)
            {
                if (!idsDoChecklist.Contains(idItem))
                    continue;

                if (string.IsNullOrEmpty(itemEnv.Resposta) || !RespostasPadrao.Todas.Contains(itemEnv.Resposta))
                    return Erro("Escolha a resposta: Conforme, Não conforme ou Não se aplica.");

                if (!itensPorId.TryGetValue(idItem, out var item))
                    return Erro("Pergunta não encontrada.");

                var urlFoto = itemEnv.UrlFoto?.Trim();
                var fotoCaminho = itemEnv.FotoCaminho?.Trim();

                if (itemEnv.Resposta == RespostasPadrao.NaoConforme)
                {
                    if (string.IsNullOrEmpty(urlFoto) && string.IsNullOrEmpty(fotoCaminho))
                        return Erro($"A pergunta \"{item.DescricaoPergunta}\" está como Não conforme e exige uma foto.");
                }
                else
                {
                    // Se mudou para Conforme ou Não aplicável, não grava observação/foto de NC
                    urlFoto = null;
                    fotoCaminho = null;
                }

                if (!string.IsNullOrEmpty(urlFoto)
                    && !(Uri.TryCreate(urlFoto, UriKind.Absolute, out var uri)
                         && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)))
                    return Erro("O link da foto precisa começar com http:// ou https://.");

                var resultado = new ResultadoInspecao
                {
                    RespostaColetada = itemEnv.Resposta,
                    Observacoes = itemEnv.Resposta == RespostasPadrao.NaoConforme && !string.IsNullOrWhiteSpace(itemEnv.Observacoes)
                        ? itemEnv.Observacoes.Trim()
                        : null,
                    UrlFotoEvidencia = string.IsNullOrEmpty(urlFoto) ? null : urlFoto,
                    FotoCaminho = string.IsNullOrEmpty(fotoCaminho) ? null : fotoCaminho,
                    DescricaoPerguntaRegistrada = item.DescricaoPergunta,
                    VersaoPergunta = item.Versao,
                    DataRegistro = agora,
                    IdInspecao = idInspecao,
                    IdItemChecklist = idItem
                };

                if (jaGravadas.TryGetValue(idItem, out var docRefExistente))
                    operacoes.Add(b => b.Set(docRefExistente, resultado));
                else
                    operacoes.Add(b => b.Create(_db.Collection(Colecoes.ResultadosInspecao).Document(), resultado));
            }

            // Atualiza status da inspeção para Finalizada no mesmo lote final
            inspecao.Status = StatusInspecao.Finalizada;
            inspecao.DataHoraFim = agora;
            operacoes.Add(b => b.Set(_db.Collection(Colecoes.Inspecoes).Document(idInspecao), inspecao));

            foreach (var bloco in operacoes.Chunk(400))
            {
                var batch = _db.StartBatch();
                foreach (var op in bloco) op(batch);
                await batch.CommitAsync();
            }

            return new ResultadoLote(true, null);
        }
    }
}
