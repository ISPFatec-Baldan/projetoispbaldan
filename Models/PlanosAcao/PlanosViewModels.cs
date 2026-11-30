namespace ProjetoISP.Baldan.Models.PlanosAcao
{
    /// <summary>Dados digitados no formulário do plano (não vão direto para o Firestore).</summary>
    public class PlanoInput
    {
        public string? IdResultadoInspecao { get; set; }
        public string? CausaNaoConformidade { get; set; }
        public string? AcaoCorretiva { get; set; }
        public string? ComoSeraRealizada { get; set; }
        public string? OndeSeraRealizada { get; set; }
        public DateTime? Prazo { get; set; }
        public string? IdResponsavelUsuario { get; set; }
        public string? CustoEstimado { get; set; }   // texto: aceita 450.50 ou 450,50
        public string? CustoDetalhe { get; set; }
    }

    /// <summary>A não conformidade que originou o plano (mostrada na tela do plano).</summary>
    public record ContextoNaoConformidade(
        string IdResultado, string Pergunta, string Setor, string DataInspecao, string? Observacoes, string? UrlFoto);

    public record CartaoPlano(PlanoAcao5W2H Plano, string Setor, string Responsavel, bool Atrasado);

    public class PlanosIndexViewModel
    {
        public List<CartaoPlano> Cartoes { get; set; } = new();
        public string Situacao { get; set; } = "pendentes";
        public string? Busca { get; set; }
        public Dictionary<string, int> Contagens { get; set; } = new();
        public int NaoConformidadesSemPlano { get; set; }
    }

    public class PlanoDetalheViewModel
    {
        public PlanoAcao5W2H Plano { get; set; } = new();
        public string Setor { get; set; } = "—";
        public string Responsavel { get; set; } = "—";
        public ContextoNaoConformidade? Contexto { get; set; }
        public List<HistoricoPrazo5W2H> Historico { get; set; } = new();
        public bool Atrasado { get; set; }
    }

    public class PlanoFormViewModel
    {
        public bool EhEdicao { get; set; }
        public string? Id { get; set; }
        public PlanoInput Dados { get; set; } = new();
        public ContextoNaoConformidade? Contexto { get; set; }
        public string? ObservacaoAnalise { get; set; }
    }
}
