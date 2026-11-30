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

        public RespostaService(FirestoreDb db)
        {
            _db = db;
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

            var itemSnap = await _db.Collection(Colecoes.ItensChecklist).Document(idItem).GetSnapshotAsync();
            if (!itemSnap.Exists) return Erro("Pergunta não encontrada.");
            var item = itemSnap.ConvertTo<ItemChecklist>();

            // A pergunta precisa estar no checklist da inspeção na data em que a inspeção começou
            var inicio = inspecao.DataHoraInicio.ToDateTime();
            var vinculos = await _db.Collection(Colecoes.ChecklistPerguntas)
                .WhereEqualTo(nameof(ChecklistPergunta.IdItemChecklist), idItem)
                .GetSnapshotAsync();

            bool noChecklist = vinculos.Documents
                .Select(d => d.ConvertTo<ChecklistPergunta>())
                .Any(v => v.IdModeloChecklist == inspecao.IdModeloChecklist && VigenciaService.Vigente(v, inicio));
            if (!noChecklist) return Erro("Esta pergunta não faz parte do checklist desta inspeção.");

            // Cada pergunta é respondida uma vez por inspeção
            var respostas = await _db.Collection(Colecoes.ResultadosInspecao)
                .WhereEqualTo(nameof(ResultadoInspecao.IdInspecao), idInspecao)
                .GetSnapshotAsync();
            if (respostas.Documents.Any(d => d.ConvertTo<ResultadoInspecao>().IdItemChecklist == idItem))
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
            return new ResultadoRegistro(true, null, documento.Id);
        }
    }
}
