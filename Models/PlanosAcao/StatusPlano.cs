namespace ProjetoISP.Baldan.Models.PlanosAcao
{
    /// <summary>Status do plano de ação (as quatro abas da tela "Gestão dos planos de ação").</summary>
    public static class StatusPlano
    {
        public const string Pendente = "Pendente";        // aguardando análise (SSMA)
        public const string EmExecucao = "Em execução";   // aprovado, sendo executado
        public const string EmAjuste = "Em ajuste";       // ajuste solicitado pela análise
        public const string Concluido = "Concluído";

        public static readonly string[] Todos = { Pendente, EmExecucao, EmAjuste, Concluido };

        /// <summary>Chave usada no endereço (?situacao=...) para cada status.</summary>
        public static readonly Dictionary<string, string> PorSituacao = new()
        {
            ["pendentes"] = Pendente,
            ["execucao"] = EmExecucao,
            ["ajuste"] = EmAjuste,
            ["concluidos"] = Concluido
        };

        public static string Titulo(string situacao) => situacao switch
        {
            "execucao" => "Em execução",
            "ajuste" => "Em ajuste",
            "concluidos" => "Concluídos",
            _ => "Pendentes"
        };

        public static string Situacao(string status) =>
            PorSituacao.FirstOrDefault(p => p.Value == status).Key ?? "pendentes";
    }
}
