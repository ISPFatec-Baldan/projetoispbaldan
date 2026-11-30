namespace ProjetoISP.Baldan.Models.Checklist
{
    /// <summary>Checklist que pode receber perguntas (todos, menos os encerrados).</summary>
    public record ChecklistOpcao(string Id, string Nome, string Situacao);

    /// <summary>Cartão de checklist no topo da tela Perguntas (com a bolinha de situação).</summary>
    public record ChecklistCartao(
        string Id, string Nome, string Versao, string Situacao, int TotalPerguntas, DateTime? Desde, DateTime? Ate);

    /// <summary>Situação: vigente, saindo (vai sair na virada da semana) ou entrando (ainda não começou).</summary>
    public record VinculoPergunta(string IdChecklist, string NomeChecklist, string Situacao, DateTime? Desde, DateTime? Ate);

    public record PerguntaItem(
        ItemChecklist Item, string NomeTopico, List<VinculoPergunta> Vinculos,
        int TotalRespostas, bool AvisoNaoAplicavel, bool EmUso);

    /// <summary>Dados da tela "Perguntas".</summary>
    public class PerguntasViewModel
    {
        public List<PerguntaItem> Perguntas { get; set; } = new();
        public List<Topico> Topicos { get; set; } = new();

        /// <summary>Checklists que aceitam perguntas (para os checkboxes das janelas).</summary>
        public List<ChecklistOpcao> Checklists { get; set; } = new();

        /// <summary>Todos os checklists, para o seletor do topo.</summary>
        public List<ChecklistCartao> ChecklistCartoes { get; set; } = new();

        /// <summary>Id do checklist em exibição. Vazio = banco de perguntas (todas).</summary>
        public string IdChecklistSelecionado { get; set; } = string.Empty;
        public int TotalBanco { get; set; }

        public string Ordem { get; set; } = "recentes";
        public string Situacao { get; set; } = "ativas";
        public string? IdTopico { get; set; }

        /// <summary>"topico" = a lista é mostrada agrupada por tópico.</summary>
        public string? Agrupar { get; set; }

        /// <summary>Quantas perguntas ativas cada tópico tem (id do tópico -> quantidade).</summary>
        public Dictionary<string, int> ContagemPorTopico { get; set; } = new();

        public int TotalAtivas { get; set; }
        public int TotalDesativadas { get; set; }
        public int UltimosChecklists { get; set; }

        /// <summary>Quando mudanças em um checklist ATIVO passam a valer.</summary>
        public string TextoVigencia { get; set; } = string.Empty;
    }
}
