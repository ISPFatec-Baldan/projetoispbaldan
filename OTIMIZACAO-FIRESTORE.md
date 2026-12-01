# Otimização de leituras do Firestore

Objetivo: gastar bem menos cota do Firebase para dar para navegar várias vezes pelo sistema.
Cada documento lido conta como 1 leitura; o plano gratuito tem 50.000 leituras por dia.

## O que gastava mais (antes)

| Tela / ação | Problema |
|---|---|
| Painel (Home) | Lia TODAS as respostas de TODAS as perguntas (aviso "não aplicável"), todas as inspeções finalizadas, todas as respostas "Não conforme" e todos os planos — a cada abertura. |
| Perguntas | Mesma leitura completa do histórico de respostas, a cada abertura. |
| Planos de ação (lista) | Lia todos os planos + todas as "Não conforme" + 2 documentos por plano (resultado e inspeção). |
| Inspeção (detalhe) | Lia a coleção inteira de perguntas e a coleção inteira de planos. |
| Inspeções (lista) | Lia as respostas de até 200 inspeções a cada filtro trocado. |
| Registrar resposta | Lia todas as respostas da inspeção para checar duplicidade (cresce a cada pergunta respondida). |
| Painel > Recorrências | A cada mudança de filtro, relia inspeções e respostas. |

## O que foi feito

1. **Cache central (`FirestoreCacheService`)** com três camadas:
   catálogo (unidades, setores, tópicos, usuários, checklists, perguntas, vínculos), movimento (planos,
   não conformidades, inspeções) e derivados (painel pronto, uso das perguntas).
2. **Invalidação por dependência**: toda gravação feita pelo sistema descarta o cache das coleções afetadas
   e de tudo que foi calculado a partir delas.
3. **Dado antigo em vez de tela vazia**: se a cota estourar, as telas continuam com o último dado guardado.
4. **Painel inteiro em cache** (5 min) e **filtros de Recorrências em memória**.
5. **Aviso "não aplicável"**: contagem agregada + só as últimas N respostas por pergunta (antes: todas), com
   cache de 15 min.
6. **Lista de planos**: resultado → setor é guardado (nunca muda), então cada documento é lido uma vez só.
7. **Lista de inspeções**: a contagem de respostas de inspeção finalizada/cancelada fica guardada por horas.
8. **Detalhe da inspeção, Duplicar checklist, validações de setor/usuário/tópico/unidade**: usam o cache
   em vez de ler coleções inteiras ou documentos soltos.
9. **Registrar resposta**: a checagem de duplicidade lê no máximo 1 documento.
10. **Correção**: Duplicar/Excluir checklist não descartavam o cache dos vínculos de perguntas.

## Ajustes opcionais (appsettings.json)

```json
"Cache": {
  "MinutosCatalogo": 10,
  "MinutosMovimento": 3,
  "MinutosPainel": 5,
  "MinutosUsoPerguntas": 15
}
```

Valores maiores = menos leituras, dados de fora (celular, console do Firebase) demoram mais para aparecer.

## Índice recomendado (uma vez)

O aviso "não aplicável" usa uma consulta que pede um índice composto na coleção `resultadosInspecao`:
`IdItemChecklist` (crescente) + `DataRegistro` (decrescente).
Sem o índice o sistema continua funcionando (usa a leitura completa, mais cara) e registra um aviso no log
com o link para criar o índice no Firebase Console.

## Limites

- O cache fica na memória do servidor: reiniciar o site limpa tudo (a primeira navegação lê o Firestore de novo).
- Com mais de um servidor rodando o site, cada um tem o seu cache.
