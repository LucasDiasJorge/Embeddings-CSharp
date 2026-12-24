# Busca semântica

Veja também: [arquitetura](architecture.md) · [API](api.md)

## Por que indexar o histórico, e não o cadastro

A intuição é embedar nome e descrição dos itens. Isso responde "notebook Dell", que um
`LIKE` já resolvia. O que um `LIKE` não resolve é o que está no **histórico**:

> "equipamentos que vivem sumindo do almoxarifado"
> "o que foi realocado por acerto de inventário no último trimestre"
> "itens parados na sala 204 que ninguém confere há meses"

Por isso o que vai para o índice é o razão, narrado em português pelo `ItemNarrator`:

```
02/03/2026 às 13:00 — Notebook Dell Latitude 5440 (etiqueta PAT-001) foi movido de
Almoxarifado Central A3 (ALM-A3) para Sala 204 — TI (SALA-204). Motivo: acerto de
inventário (item encontrado em local divergente). Responsável: Ana, auditoria interna.
Contagem de inventário 019… Observação: Encontrado em localização divergente durante a contagem.
```

Esse texto carrega nome, etiqueta, **os dois lugares por extenso**, o motivo, quem fez e
quando. Um par de GUIDs não carregaria nada disso — e é essa diferença que decide se a
busca funciona.

`POST /v1/insights/items/search` busca nesses eventos e **agrega o resultado por item**,
devolvendo cada item com localização atual, há quantos dias não é visto, e as narrativas
que justificaram o casamento:

```json
{ "prompt": "o que vive sumindo do almoxarifado?", "top": 3 }
```

Primeiro item da resposta de uma [execução real](#reproduzindo-o-exemplo), com alguns campos e
evidências omitidos:

```json
[
  {
    "sku": "PAT-001",
    "name": "Notebook Dell Latitude 5440",
    "status": "Missing",
    "currentLocation": "Almoxarifado Central A3 (ALM-A3)",
    "daysSinceLastSeen": 0,
    "score": 0.6002203582535348,
    "matchCount": 5,
    "evidence": [
      {
        "text": "24/12/2026 às 11:28 — Notebook Dell Latitude 5440 (etiqueta PAT-001) era esperado em Almoxarifado Central A3 (ALM-A3) e não foi encontrado; passou a constar como faltante. Responsável: Ana, auditoria interna. Contagem de inventário 01a2a7cf-5591-7ba9-b5c2-f9d16f20c875. Observação: Esperado na localização auditada e não encontrado.",
        "score": 0.6002203582535348
      }
    ]
  }
]
```

A `evidence` não é enfeite: num sistema de auditoria, "o modelo achou que sim" não é
resposta aceitável. O usuário precisa ver **quais** eventos casaram para decidir se concorda.

## Ligando

Com os serviços do `compose.yaml` no ar, baixe o modelo (download de 2,5 GB):

```bash
docker compose up -d --wait
docker compose exec ollama ollama pull qwen3-embedding:4b
```

Em desenvolvimento o embedding já vem ligado (`appsettings.Development.json`) e a tabela é criada
no startup. A configuração completa é esta:

```json
"Embeddings": {
  "Enabled": true,
  "Endpoint": "http://localhost:11434",
  "Model": "qwen3-embedding:4b",
  "Dimensions": 2560,
  "TruncateDimensions": false
}
```

Fora de desenvolvimento, crie a tabela com
[`schema_embeddings.sql`](../src/Inventory.Infrastructure/sql/schema_embeddings.sql). Se a API já
tinha histórico quando o embedding foi ligado, indexe o que já existe:

```bash
curl -X POST localhost:5180/v1/insights/reindex
```

A partir daí, cada movimentação e cada fechamento de contagem alimentam o índice
automaticamente, **depois** do commit (índice atrasado se reconstrói; razão inconsistente, não).

## Três detalhes que decidem a qualidade

**1. Embedding assimétrico.** A pergunta recebe a instrução que a família Qwen3-Embedding
espera (`Instruct: {tarefa}\nQuery: {pergunta}`); o documento vai cru. Embedar os dois do
mesmo jeito é o erro mais comum e derruba o recall silenciosamente. A instrução está em
`Embeddings:QueryInstruction` e vale ajustá-la ao seu vocabulário.

**2. Limite de 2000 dimensões do pgvector.** Índices HNSW e IVFFlat não aceitam mais que
isso, e `qwen3-embedding:4b` gera **2560** — ou seja, com a configuração padrão toda busca
é *scan sequencial*. Tudo bem em um acervo pequeno; inviável com centenas de milhares de
linhas de razão. A saída é Matryoshka:

```json
"Embeddings": { "Dimensions": 1024, "TruncateDimensions": true }
```

Recrie `item_narratives` com `vector(1024)`, rode o reindex e crie o índice:

```sql
CREATE INDEX ix_item_narratives_embedding ON item_narratives USING hnsw (embedding vector_cosine_ops);
```

Requer um Ollama recente (que aceite o parâmetro `dimensions`); se o modelo não suportar,
o gerador falha na primeira chamada com uma mensagem dizendo exatamente isso, em vez de
gravar vetores errados no banco.

**3. O índice é descartável.** Ele é derivado do razão. Trocou de modelo? `DROP TABLE`,
recria com a nova dimensão, `POST /v1/insights/reindex`. Nada de histórico se perde,
porque histórico nunca esteve lá.

## Sem Ollama

É a forma mais rápida de testar a API, porque dispensa o modelo e o container do Ollama:

```bash
docker compose up -d --wait postgres
dotnet run --project src/Inventory.Api -- --Embeddings:Enabled=false
```

Com `Embeddings:Enabled: false`, entra o `NoOpItemNarrativeIndex` e a aplicação inteira
funciona — cadastro, movimentação, auditoria, `GET /history`, `GET /insights`. Só as rotas
de busca semântica respondem `409 insight.index_disabled`. É deliberado: lista vazia
passaria por "não existe nada assim no acervo", que é uma mentira diferente.

## Reproduzindo o exemplo

Com a API no ar, o embedding ligado e o banco vazio, este script (precisa de `bash`, `curl` e `jq`)
monta o cenário e faz a pergunta:

```bash
api=http://localhost:5180/v1
post() { curl -sf -X POST "$api/$1" -H 'Content-Type: application/json' -d "${2:-{\}}"; }

almox=$(post locations '{"code":"ALM-A3","name":"Almoxarifado Central A3"}' | jq -r .id)
sala=$(post locations '{"code":"SALA-204","name":"Sala 204 — TI"}' | jq -r .id)

item() { post items "{\"sku\":\"$1\",\"name\":\"$2\",\"locationId\":\"$almox\",\"actor\":\"lucas\"}" | jq -r .id; }
notebook=$(item PAT-001 "Notebook Dell Latitude 5440")
cadeira=$(item PAT-002 "Cadeira de escritório ergonômica")
projetor=$(item PAT-003 "Projetor Epson PowerLite")

# Audita o almoxarifado lendo só as etiquetas informadas: o resto vira faltante.
contar() {
  local contagem=$(post inventory-counts "{\"locationId\":\"$almox\",\"auditor\":\"Ana, auditoria interna\"}" | jq -r .id)
  for sku in "$@"; do post inventory-counts/$contagem/scans "{\"sku\":\"$sku\"}" > /dev/null; done
  post inventory-counts/$contagem/close | jq -c '{accuracy, faltantes: [.missing[].sku]}'
}
mover() { post items/$1/move "{\"destinationLocationId\":\"$2\",\"actor\":\"lucas\",\"note\":\"$3\"}" > /dev/null; }

contar PAT-002 PAT-003                             # o notebook some
mover $notebook $sala "encontrado na sala 204"     # reaparece
mover $notebook $almox "devolvido"
mover $cadeira $sala "troca de andar"
contar PAT-003                                     # e some de novo

post insights/items/search '{"prompt":"o que vive sumindo do almoxarifado?","top":3}' | jq
```

As contagens devolvem o notebook como faltante nas duas vezes:

```
{"accuracy":0.6666666666666666,"faltantes":["PAT-001"]}
{"accuracy":0.5,"faltantes":["PAT-001"]}
```

E a busca devolve os três itens nesta ordem (os scores mudam um pouco a cada execução, porque a
narrativa inclui a data e o id da contagem):

| `score` | Item | Eventos casados |
|---|---|---|
| 0.600 | PAT-001 Notebook Dell Latitude 5440 | 5 |
| 0.537 | PAT-002 Cadeira de escritório ergonômica | 3 |
| 0.522 | PAT-003 Projetor Epson PowerLite | 3 |

A busca sempre devolve os itens mais próximos, mesmo os que não respondem à pergunta: a cadeira e o
projetor nunca sumiram. E a ordem vem do melhor evento de cada item, não de quantas vezes ele sumiu;
para essa contagem exata, use `GET /v1/items/{id}/insights`, no campo `timesReportedMissing`.
