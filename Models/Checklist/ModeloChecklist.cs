using Google.Cloud.Firestore;

namespace ProjetoISP.Baldan.Models.Checklist
{
    /// <summary>
    /// Um checklist (e a sua versão). Vale para TODOS os setores. Só um checklist fica ativo por vez;
    /// ativar ou trocar o checklist passa a valer na próxima semana (veja SituacaoChecklist).
    /// </summary>
    [FirestoreData]
    public class ModeloChecklist
    {
        [FirestoreDocumentId]
        public string? Id { get; set; }

        [FirestoreProperty]
        public string Nome { get; set; }

        // Rótulo da versão (ex.: 1.0, 2026-12)
        [FirestoreProperty]
        public string Versao { get; set; }

        [FirestoreProperty]
        public Timestamp DataCriacao { get; set; }

        // Período em que o checklist está (ou esteve) ativo. Sem AtivoDesde = rascunho.
        [FirestoreProperty]
        public Timestamp? AtivoDesde { get; set; }

        [FirestoreProperty]
        public Timestamp? AtivoAte { get; set; }
    }
}
