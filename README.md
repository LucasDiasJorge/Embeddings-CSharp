# Embeddings-CSharp

An inventory API in .NET 10 that remembers everything that happened to each item, and answers
questions about it in natural language, with every answer backed by evidence.

## The problem

Items disappear from stock. The system knows where each item *should* be, but it can't answer
"what keeps going missing from the warehouse?".

## The solution

Every change to an item writes a line to its history. A stock count compares the system with the
real world and corrects it. Semantic search, using [Ollama](https://ollama.com/) and
[pgvector](https://github.com/pgvector/pgvector), runs over that history, all on your machine.

## Example

Three items were registered. The notebook was missing in one count, turned up in another room, was
returned, and was missing again in the next count. Then we asked:

```json
{ "prompt": "o que vive sumindo do almoxarifado?", "top": 3 }
```

First of the three results (some fields omitted; the history is written in Portuguese):

```json
{
  "sku": "PAT-001",
  "name": "Notebook Dell Latitude 5440",
  "status": "Missing",
  "score": 0.6002203582535348,
  "matchCount": 5,
  "evidence": [
    {
      "text": "24/12/2026 às 11:28 — Notebook Dell Latitude 5440 (etiqueta PAT-001) era esperado em Almoxarifado Central A3 (ALM-A3) e não foi encontrado; passou a constar como faltante. Responsável: Ana, auditoria interna. Contagem de inventário 01a2a7cf-5591-7ba9-b5c2-f9d16f20c875. Observação: Esperado na localização auditada e não encontrado.",
      "score": 0.6002203582535348
    }
  ]
}
```

The question says "sumindo" (disappearing); the history says "não foi encontrado" (was not found).
The other two items, which never went missing, scored 0.54 and 0.52.
[Reproduce this run](docs/semantic-search.md#reproduzindo-o-exemplo).

## How it works

```mermaid
flowchart LR
    client([Client]) -->|register, move, count| api[Inventory API]
    api -->|state + history, same transaction| ledger[(Postgres<br/>item history)]
    ledger -->|each line narrated as text| ollama[Ollama<br/>qwen3-embedding]
    ollama -->|vectors| index[(pgvector<br/>rebuildable index)]
    client -->|question| api
    api -->|closest events, grouped by item| index
```

## Quick start

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download) and Docker.

**Without Ollama** (fastest). Everything works except semantic search:

```bash
git clone https://github.com/LucasDiasJorge/Embeddings-CSharp.git
cd Embeddings-CSharp
docker compose up -d --wait postgres
dotnet run --project src/Inventory.Api -- --Embeddings:Enabled=false
```

The API is at `http://localhost:5180`. Check it from another terminal:

```bash
curl http://localhost:5180/openapi/v1.json
```

**With semantic search.** Stop the API, start Ollama and download the model (2.5 GB, on top of the
Ollama image, which is 3.5 GB):

```bash
docker compose up -d --wait
docker compose exec ollama ollama pull qwen3-embedding:4b
dotnet run --project src/Inventory.Api
```

Next: [walk through a full stock count](docs/api.md#fluxo-completo-de-uma-auditoria). Run the tests
that need no infrastructure with `dotnet test --filter "Category!=Integration"`.

## Design decisions

- **Append-only history.** No code path updates or deletes a history line, and no item changes
  without writing one. [More](docs/architecture.md#decisões-de-projeto)
- **Disposable index.** Vectors are derived from the history, so changing models means rebuilding
  the index, not losing data. [More](docs/semantic-search.md#três-detalhes-que-decidem-a-qualidade)
- **Works without AI.** With embeddings off, only the search routes answer `409`; an empty list
  would wrongly suggest that nothing matched. [More](docs/semantic-search.md#sem-ollama)
- **Evidence in every result.** Each hit carries the events that matched, so a person can check
  the answer. [More](docs/semantic-search.md#por-que-indexar-o-histórico-e-não-o-cadastro)

## Smaller samples

| Sample | What it teaches |
|---|---|
| [`01-hello-embeddings`](samples/01-hello-embeddings) | Turning text into vectors with Ollama, in one file |
| [`02-product-search`](samples/02-product-search) | Storing vectors in Postgres and searching products by meaning |

## Limitations

- There is no authentication, and `actor` comes from the client. Don't expose the API as it is.
- Search ranks by the best matching event, not by how often it happened, and always returns the
  closest items, even when none is a good match.

## License

[MIT](LICENSE).
