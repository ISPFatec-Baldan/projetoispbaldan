namespace ProjetoISP.Baldan.Models.Checklist
{
    /// <summary>Situação de um checklist, calculada pelas datas AtivoDesde / AtivoAte.</summary>
    public static class SituacaoChecklist
    {
        public const string Ativo = "Ativo";          // vale nesta semana
        public const string Agendado = "Agendado";    // começa a valer na próxima semana
        public const string Rascunho = "Rascunho";    // ainda não foi ativado
        public const string Encerrado = "Encerrado";  // já foi ativo e foi substituído

        public static string De(ModeloChecklist checklist, DateTime agoraUtc)
        {
            if (checklist.AtivoDesde == null) return Rascunho;

            if (checklist.AtivoDesde.Value.ToDateTime() > agoraUtc) return Agendado;

            if (checklist.AtivoAte != null && checklist.AtivoAte.Value.ToDateTime() <= agoraUtc) return Encerrado;

            return Ativo;
        }

        /// <summary>Checklist encerrado não recebe mais mudanças de perguntas.</summary>
        public static bool Editavel(string situacao) => situacao != Encerrado;

        /// <summary>Em rascunho ou agendado ainda não está valendo: mudanças nas perguntas valem na hora.</summary>
        public static bool AindaNaoEstaValendo(string situacao) => situacao == Rascunho || situacao == Agendado;

        /// <summary>Nome da classe de cor (bolinha) no CSS.</summary>
        public static string Classe(string situacao) => situacao.ToLowerInvariant();
    }
}
