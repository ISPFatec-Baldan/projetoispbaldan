using Google.Cloud.Firestore;
using ProjetoISP.Baldan.Models.Checklist;
using ProjetoISP.Baldan.Models.Inspecoes;

namespace ProjetoISP.Baldan.Services
{
    public record ResultadoRegistro(bool Sucesso, string? Erro, string? IdResultado);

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
    }
}
