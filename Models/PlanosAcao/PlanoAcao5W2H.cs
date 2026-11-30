using Google.Cloud.Firestore;

namespace ProjetoISP.Baldan.Models.PlanosAcao
{
    /// <summary>Plano de ação 5W2H criado a partir de uma não conformidade.</summary>
    [FirestoreData]
    public class PlanoAcao5W2H
    {
        [FirestoreDocumentId]
        public string? Id { get; set; }

        // Nome do plano: a pergunta reprovada (texto da época da resposta)
        [FirestoreProperty]
        public string DescricaoDesvio { get; set; }

        // Why - Qual foi a causa da não conformidade?
        [FirestoreProperty]
        public string? CausaNaoConformidade { get; set; }

        // What - O que será feito?
        [FirestoreProperty]
        public string AcaoCorretiva { get; set; }

        // How - Como será realizada a ação?
        [FirestoreProperty]
        public string? ComoSeraRealizada { get; set; }

        // Where - Onde será realizada?
        [FirestoreProperty]
        public string? OndeSeraRealizada { get; set; }

        // When - Qual o prazo?
        [FirestoreProperty]
        public Timestamp Prazo { get; set; }

        // How much - Qual o custo estimado?
        [FirestoreProperty]
        public double? CustoEstimado { get; set; }

        [FirestoreProperty]
        public string? CustoDetalhe { get; set; }

        // Who - Quem será o responsável?
        [FirestoreProperty]
        public string IdResponsavelUsuario { get; set; }

        // Veja StatusPlano
        [FirestoreProperty]
        public string Status { get; set; }

        // Motivo do último pedido de ajuste
        [FirestoreProperty]
        public string? ObservacaoAnalise { get; set; }

        [FirestoreProperty]
        public Timestamp DataCriacao { get; set; }

        [FirestoreProperty]
        public Timestamp? DataAnalise { get; set; }

        [FirestoreProperty]
        public Timestamp? DataConclusao { get; set; }

        [FirestoreProperty]
        public string? AnalisadoPor { get; set; }

        [FirestoreProperty]
        public string IdResultadoInspecao { get; set; }
    }
}
