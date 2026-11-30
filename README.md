# ISP — Sistema de Inspeção de Segurança Periódica
## Baldan & Fatec Matão

O **ISP (Inspeção de Segurança Periódica)** é um sistema desenvolvido para auxiliar a Baldan na gestão, organização e acompanhamento de inspeções de segurança, checklists, não conformidades e planos de ação.

O projeto tem como objetivo centralizar informações, substituir controles manuais e facilitar o acompanhamento dos processos de inspeção e correção de problemas identificados nos setores da empresa.

A aplicação foi desenvolvida como um sistema web utilizando ASP.NET Core MVC, com armazenamento de dados no Google Cloud Firestore e integração com autenticação Microsoft.

---

# Tecnologias utilizadas

O projeto utiliza as seguintes tecnologias:

| Tecnologia | Finalidade |
|---|---|
| C# | Linguagem principal de programação |
| ASP.NET Core MVC | Estrutura principal da aplicação web |
| .NET 8 | Plataforma de execução |
| Razor Views | Construção das interfaces |
| HTML5 | Estrutura das páginas |
| CSS3 | Estilização e identidade visual |
| JavaScript | Interações e funcionalidades dinâmicas |
| Bootstrap | Componentes e responsividade |
| Chart.js | Construção dos gráficos do dashboard |
| Google Cloud Firestore | Banco de dados NoSQL |
| Google.Cloud.Firestore | Integração com o Firestore |
| Microsoft Identity Web | Integração com autenticação Microsoft |
| Microsoft Entra ID / OpenID Connect | Autenticação de usuários |

---

# Estrutura do projeto

A aplicação segue o padrão arquitetural MVC (Model-View-Controller), separando responsabilidades entre dados, interface e lógica de aplicação.

```text
ISP02/
│
├── Controllers/
│   ├── AcessoController/
│   │   └── UsuarioController.cs
│   │
│   ├── ChecklistController/
│   │   ├── ItemChecklistController.cs
│   │   ├── ModeloChecklistController.cs
│   │   └── PerguntasController.cs
│   │
│   ├── InpecoesController/
│   │   ├── InspecoesISPController.cs
│   │   └── ResultadoInspecaoController.cs
│   │
│   ├── PlanosAcaoController/
│   │   ├── HistoricoPrazo5W2HController.cs
│   │   └── PlanoAcao5W2HController.cs
│   │
│   ├── SetoresController/
│   │   ├── SetorAreaController.cs
│   │   └── UnidadesController.cs
│   │
│   ├── ContaController.cs
│   └── HomeController.cs
│
├── Models/
│   ├── Acesso/
│   ├── Checklist/
│   ├── Inspecoes/
│   ├── PlanosAcao/
│   ├── Setores/
│   ├── DashboardViewModel.cs
│   └── ErrorViewModel.cs
│
├── Services/
│   ├── ChecklistService.cs
│   ├── PainelService.cs
│   ├── RecorrenciaService.cs
│   ├── RespostaService.cs
│   └── VigenciaService.cs
│
├── Views/
│   ├── Conta/
│   ├── Home/
│   ├── InspecoesISP/
│   ├── ModeloChecklist/
│   ├── Perguntas/
│   ├── PlanoAcao5W2H/
│   ├── SetorArea/
│   ├── Unidades/
│   ├── Usuario/
│   └── Shared/
│
├── wwwroot/
│   ├── css/
│   ├── js/
│   └── favicon.ico
│
├── Colecoes.cs
├── Program.cs
├── appsettings.json
├── firebase-key.json
├── ProjetoISP.Baldan.csproj
├── ProjetoISP.Baldan.sln
└── README.md
```

### Responsabilidade das principais pastas

**Controllers:** recebem as requisições, executam as operações necessárias e controlam o fluxo entre interface e banco de dados.

**Models:** armazenam as estruturas de dados, entidades e modelos utilizados pelas telas.

**Services:** concentram regras de negócio e operações compartilhadas, evitando duplicação de lógica nos controllers.

**Views:** contêm as interfaces exibidas aos usuários.

**wwwroot:** armazena os arquivos estáticos, como folhas de estilo CSS, scripts JavaScript e imagens.

**Colecoes.cs:** centraliza os nomes das coleções utilizadas no Google Cloud Firestore.

**Program.cs:** configura os serviços, autenticação, autorização, banco de dados e inicialização da aplicação.

---

# Funcionalidades do sistema

## Dashboard — Painel principal

O dashboard é a tela inicial do ISP e apresenta informações gerais sobre o andamento das inspeções e dos planos de ação.

### Indicadores apresentados

- Taxa de conformidade da semana.
- Planos pendentes de análise.
- Não conformidades reincidentes.
- Total de inspeções do mês.
- Checklists realizados na semana.

Os indicadores possuem informações comparativas de tendência, quando disponíveis.

### Checklists por setor

Apresenta a situação dos checklists dos setores durante a semana, permitindo visualizar o andamento das atividades.

### Recorrências registradas

Apresenta perguntas ou situações de não conformidade que aparecem repetidamente nas inspeções.

Permite consultar recorrências considerando:

- Período inicial.
- Período final.
- Setor específico.

### Gráfico de status das ações

Apresenta a distribuição dos planos de ação conforme seus respectivos status.

O dashboard possui seletor de visualização, permitindo alternar entre:

- Gráfico de rosca.
- Gráfico de setores.
- Gráfico de barras.
- Gráfico de linha.

A alteração do formato é realizada diretamente na interface, sem necessidade de recarregar a página.

### Atenção necessária

Apresenta situações que precisam de acompanhamento, destacando pontos de atenção e possíveis problemas identificados pelo sistema.

---

## Gestão de inspeções

O módulo de inspeções permite registrar, acompanhar e consultar as inspeções de segurança realizadas nos setores.

### Funcionalidades

- Consultar inspeções cadastradas.
- Iniciar uma nova inspeção.
- Selecionar setor e inspetor.
- Utilizar o checklist vigente.
- Responder às perguntas da inspeção.
- Registrar respostas de conformidade.
- Identificar não conformidades.
- Consultar detalhes de uma inspeção.
- Finalizar inspeções.
- Cancelar inspeções.
- Excluir registros conforme as operações disponíveis.

### Filtros de consulta

A listagem de inspeções permite filtrar os registros por:

- Período.
- Setor.
- Status.
- Apenas não conformidades.

### Resultados das inspeções

Cada inspeção pode apresentar informações como:

- Quantidade total de perguntas.
- Perguntas respondidas.
- Respostas conformes.
- Respostas não conformes.
- Respostas não aplicáveis.
- Taxa de conformidade.

As não conformidades podem ser utilizadas como origem para a criação de planos de ação.

---

## Gestão de checklists

O módulo de checklists permite administrar os modelos utilizados nas inspeções.

### Funcionalidades

- Cadastrar novos modelos de checklist.
- Consultar modelos existentes.
- Editar modelos.
- Definir nome e versão.
- Duplicar modelos.
- Ativar um checklist.
- Agendar a ativação de um checklist.
- Cancelar agendamentos.
- Excluir modelos conforme as regras do sistema.

### Controle de versões e vigência

Os checklists possuem controle de versão e período de vigência.

O sistema trabalha com a regra de utilização de um checklist ativo por vez para os setores.

A ativação ou substituição de um modelo passa a valer na próxima semana, conforme as regras de vigência implementadas.

Isso permite organizar a atualização dos procedimentos de inspeção sem misturar versões durante um mesmo período de utilização.

---

## Gestão de perguntas

O módulo de perguntas permite administrar as questões utilizadas nos checklists.

### Funcionalidades

- Cadastrar perguntas.
- Editar perguntas existentes.
- Remover perguntas.
- Reativar perguntas.
- Criar tópicos.
- Organizar perguntas por tópicos.
- Vincular perguntas aos modelos de checklist.
- Consultar perguntas cadastradas.

O sistema também possui recursos para analisar a utilização das perguntas e identificar recorrências nas respostas das inspeções.

---

## Planos de ação — Metodologia 5W2H

O módulo de planos de ação permite organizar as medidas corretivas relacionadas às não conformidades identificadas durante as inspeções.

A metodologia 5W2H é utilizada para estruturar as informações necessárias à execução das ações.

### Informações registradas

- Causa da não conformidade.
- Ação corretiva.
- Como será realizada.
- Onde será realizada.
- Prazo para execução.
- Responsável pela ação.
- Custo estimado.
- Detalhamento do custo.

### Funcionalidades

- Cadastrar planos de ação.
- Vincular planos às não conformidades.
- Consultar planos existentes.
- Editar planos.
- Aprovar planos.
- Solicitar ajustes.
- Concluir planos.
- Alterar prazos.
- Excluir planos.
- Consultar histórico de alterações de prazo.

### Acompanhamento

A listagem permite consultar os planos conforme sua situação e realizar buscas.

O sistema também identifica planos atrasados e apresenta a quantidade de não conformidades que ainda não possuem um plano de ação associado.

### Histórico de prazos

As alterações de prazo possuem histórico próprio, permitindo acompanhar as modificações realizadas e seus respectivos motivos.

---

## Cadastro de unidades

O módulo de unidades permite registrar as unidades da empresa.

### Informações cadastradas

- Nome da unidade.
- Cidade.
- Estado.

### Funcionalidades

- Listar unidades.
- Cadastrar unidades.
- Consultar detalhes.
- Editar informações.
- Excluir registros.

---

## Cadastro de setores

O módulo de setores permite organizar os setores ou áreas vinculados às unidades cadastradas.

### Informações cadastradas

- Nome do setor.
- Unidade relacionada.
- URL da foto da equipe.

### Funcionalidades

- Listar setores.
- Cadastrar setores.
- Consultar detalhes.
- Editar informações.
- Excluir registros.

Os setores são utilizados em diferentes partes do sistema, como inspeções, checklists, usuários e indicadores do dashboard.

---

## Cadastro de usuários

O módulo de usuários permite administrar os registros dos usuários vinculados ao ISP.

### Informações cadastradas

- Nome.
- Cargo.
- E-mail.
- Perfil de acesso.
- Setor relacionado.

O controller de usuários contempla operações de consulta, cadastro, edição e exclusão.

---

## Autenticação e perfil do usuário

O sistema possui uma tela própria de entrada e integração com a autenticação Microsoft por meio do Microsoft Identity Web e OpenID Connect.

### Funcionalidades

- Tela de login.
- Autenticação integrada à conta Microsoft.
- Proteção das páginas por autenticação.
- Identificação do usuário conectado.
- Menu de perfil no canto superior direito.
- Janela de perfil com identificação do usuário.
- Opção para sair da conta.

A aplicação utiliza uma política global que exige autenticação para acessar as páginas, com exceção das rotas explicitamente liberadas.

---

# Identidade visual e interface

A interface utiliza uma identidade visual alinhada à Baldan, com predominância de tons de vermelho e elementos neutros.

### Características visuais

- Menu lateral de navegação.
- Identificação visual da marca.
- Painéis e cartões de indicadores.
- Tabelas e formulários padronizados.
- Elementos de navegação por módulos.
- Menu de perfil do usuário.
- Mensagens de sucesso, atenção e erro.
- Organização responsiva das páginas.

As cores principais utilizadas na identidade visual incluem:

- Vermelho institucional: `#E30613`.
- Vermelho principal da interface: `#B5121B`.
- Vermelho escuro para interações: `#8E0E15`.
- Fundo geral: `#F4F6F8`.
- Superfícies e cartões: `#FFFFFF`.

---

# Banco de dados — Google Cloud Firestore

O ISP utiliza o Google Cloud Firestore como banco de dados NoSQL.

A integração é realizada por meio do pacote `Google.Cloud.Firestore`.

As operações de leitura e gravação são executadas pelos controllers e serviços da aplicação.

### Coleções utilizadas

Os nomes das coleções estão centralizados no arquivo `Colecoes.cs`.

| Coleção | Finalidade |
|---|---|
| `usuarios` | Registros de usuários |
| `modelosChecklist` | Modelos e versões de checklists |
| `itensChecklist` | Itens relacionados aos checklists |
| `inspecoes` | Registros das inspeções |
| `resultadosInspecao` | Respostas e resultados das inspeções |
| `planosAcao` | Planos de ação |
| `historicosPrazo` | Histórico de alterações de prazo |
| `historicosPergunta` | Histórico relacionado às perguntas |
| `topicos` | Tópicos de organização das perguntas |
| `checklistsPerguntas` | Vínculos entre perguntas e checklists |
| `setores` | Setores e áreas da empresa |
| `unidades` | Unidades da empresa |

### Serviços de aplicação

**ChecklistService:** realiza consultas de modelos de checklist e identifica o modelo ativo.

**PainelService:** reúne e prepara os dados utilizados no dashboard.

**RecorrenciaService:** analisa respostas e identifica situações reincidentes.

**RespostaService:** centraliza o registro dos resultados das inspeções.

**VigenciaService:** controla regras relacionadas aos períodos de vigência dos checklists.

---

# Fluxo geral de funcionamento

O funcionamento geral da aplicação segue a arquitetura:

```text
              USUÁRIO
                 |
                 v
          INTERFACE WEB
          Razor Views
                 |
                 v
            CONTROLLERS
          Regras e operações
                 |
                 v
             SERVICES
          Regras de negócio
                 |
                 v
        GOOGLE CLOUD FIRESTORE
             Banco de dados
                 |
                 v
        RETORNO DAS INFORMAÇÕES
                 |
                 v
          INTERFACE WEB
```

### Fluxo operacional das inspeções

1. O usuário acessa o sistema.
2. Seleciona o módulo de inspeções.
3. Inicia uma nova inspeção.
4. Seleciona o setor e o inspetor.
5. O sistema utiliza o checklist vigente.
6. As perguntas são respondidas.
7. Os resultados são registrados no Firestore.
8. As não conformidades podem gerar planos de ação.
9. Os responsáveis acompanham e executam as ações.
10. Os indicadores são atualizados no painel conforme os dados disponíveis.

---

# Configuração e instalação

## Requisitos necessários

Para executar o projeto, são necessários:

- Windows, Linux ou macOS.
- .NET 8 SDK.
- Visual Studio 2022 com desenvolvimento ASP.NET e Web ou ambiente compatível com .NET CLI.
- Acesso a um projeto Google Cloud com Firestore configurado.
- Credenciais de uma conta de serviço do Google Cloud.
- Configurações de autenticação Microsoft Entra ID.

## Clonagem do repositório

```bash
git clone https://github.com/ISPFatec-Baldan/projetoispbaldan.git
```

Entre na pasta do projeto:

```bash
cd projetoispbaldan/ISP02
```

## Configuração do Google Cloud Firestore

O projeto utiliza o arquivo de credenciais:

```text
firebase-key.json
```

Esse arquivo deve ser colocado na raiz do projeto, junto ao `Program.cs`.

O arquivo é utilizado para autenticar a aplicação no Google Cloud Firestore.

**Importante:** o arquivo de credenciais contém informações sensíveis e não deve ser enviado ao GitHub ou compartilhado publicamente.

O projeto também utiliza a configuração:

```json
{
  "Firebase": {
    "ProjectId": "SEU_PROJECT_ID"
  }
}
```

O valor de `ProjectId` deve corresponder ao projeto configurado no Google Cloud.

## Configuração da autenticação Microsoft

A autenticação Microsoft utiliza a seção `AzureAd` do arquivo `appsettings.json`.

É necessário configurar os dados da aplicação registrada no Microsoft Entra ID, conforme o ambiente da Baldan.

As configurações devem incluir os parâmetros exigidos pela integração Microsoft Identity Web, como:

- Instance.
- Domain.
- TenantId.
- ClientId.
- CallbackPath.

Os valores devem ser fornecidos pelo administrador responsável pelo ambiente Microsoft.

Não compartilhe segredos de autenticação em repositórios públicos.

## Restauração dos pacotes

Execute:

```bash
dotnet restore
```

## Compilação

Para compilar o projeto:

```bash
dotnet build
```

## Execução

Para iniciar a aplicação:

```bash
dotnet run
```

O endereço local será apresentado no terminal. Utilize a URL HTTP ou HTTPS indicada pela aplicação.

---

# Configurações importantes

### Arquivo Program.cs

Responsável por:

- Inicializar a aplicação ASP.NET Core.
- Configurar autenticação Microsoft.
- Configurar autorização.
- Registrar os controllers e as views.
- Configurar a conexão com o Firestore.
- Registrar os serviços utilizados pela aplicação.
- Configurar arquivos estáticos.
- Definir as rotas principais.

### Arquivo appsettings.json

Armazena as configurações gerais da aplicação, incluindo parâmetros de conexão e autenticação.

### Arquivo ProjetoISP.Baldan.csproj

Define a estrutura do projeto, a versão do .NET e as dependências utilizadas.

### Arquivo ProjetoISP.Baldan.sln

Contém a solução utilizada para abrir e administrar o projeto pelo Visual Studio.

---

# Equipe de desenvolvimento

Projeto desenvolvido por estudantes do curso de Desenvolvimento de Software Multiplataforma da Fatec Matão, em parceria com a empresa Baldan.

| Integrante | Responsabilidade |
|---|---|
| Eduardo Alves | Infrastructure |
| Ygor Gabriel | Manager |
| Gabriel Alves | Engine |
| Igor Torrichelli | Sustentation |
| Thiago Tumang | Architecture |
| Humberto Gomes | Sustentation |

---

# Informações acadêmicas e institucionais

**Instituição:** Centro Paula Souza — Fatec Matão "Luiz Marchesan"

**Curso:** Tecnologia em Desenvolvimento de Software Multiplataforma

**Tipo de trabalho:** Projeto Interdisciplinar (PI)

**Período:** 2º Semestre de 2026

**Empresa parceira:** Baldan — Máquinas e Implementos Agrícolas.

**Documentação complementar:**

[Documentação do Projeto ISP — Notion](https://app.notion.com/p/Projeto-ISP-Baldan-3bfad5cda97f80879e27d08b146772f2?source=copy_link)

---

# Considerações finais

O ISP foi desenvolvido para centralizar e facilitar o gerenciamento das inspeções de segurança periódicas da Baldan.

A plataforma reúne funcionalidades de cadastro, organização de checklists, realização de inspeções, identificação de não conformidades e acompanhamento de planos de ação.

Com a integração ao Google Cloud Firestore e à autenticação Microsoft, o sistema oferece uma estrutura centralizada para armazenar informações e controlar o acesso dos usuários.

O projeto permanece em evolução, com possibilidade de incorporar novos recursos de avaliação, indicadores e notificações conforme as necessidades identificadas junto à empresa parceira.

**ISP — Sistema de Inspeção de Segurança Periódica.**

Desenvolvido pela equipe Fatec Matão em parceria com a Baldan.
