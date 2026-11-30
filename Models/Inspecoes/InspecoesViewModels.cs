namespace ProjetoISP.Baldan.Models.Inspecoes
{
    public record InspecaoLinha(
        string Id, DateTime Inicio, string Setor, string Inspetor, string Checklist, string Status,
        int TotalPerguntas, int Respondidas, int Conformes, int NaoConformes, decimal? Taxa);

    /// <summary>Dados da lista de inspeções.</summary>
    public class InspecoesIndexViewModel
    {
        public List<InspecaoLinha> Inspecoes { get; set; } = new();
        public List<SetorOpcao> Setores { get; set; } = new();

        public string Periodo { get; set; } = "semana";
        public string? IdSetor { get; set; }
        public string? Status { get; set; }
        public bool ApenasNaoConformes { get; set; }

        public string? ChecklistAtivo { get; set; }
    }

    /// <summary>Uma pergunta do checklist da inspeção e, se houver, a resposta dada.</summary>
    public record RespostaPergunta(
        string IdItem, string Pergunta, ResultadoInspecao? Resposta, string? IdResultado,
        string? IdPlano, string? StatusPlano);

    public record GrupoTopico(string Topico, List<RespostaPergunta> Perguntas);

    /// <summary>Dados da tela de uma inspeção.</summary>
    public class InspecaoDetalheViewModel
    {
        public string Id { get; set; } = string.Empty;
        public InspecaoISP Inspecao { get; set; } = new();
        public string Setor { get; set; } = "—";
        public string Inspetor { get; set; } = "—";
        public string Checklist { get; set; } = "—";

        public List<GrupoTopico> Grupos { get; set; } = new();

        public int Total { get; set; }
        public int Respondidas { get; set; }
        public int Conformes { get; set; }
        public int NaoConformes { get; set; }
        public int NaoAplicaveis { get; set; }
        public decimal? Taxa { get; set; }
        public int NaoConformesSemPlano { get; set; }
    }
}
