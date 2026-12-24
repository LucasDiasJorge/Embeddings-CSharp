# 02 · Product search

API mínima que guarda produtos e seus embeddings no Postgres e encontra os mais próximos de uma
pergunta em linguagem natural.

**O que ensina:**

- guardar vetores numa coluna `vector` do pgvector com EF Core e ordenar por distância de cosseno;
- montar o texto do embedding com título, categoria, resumo e descrição, em vez de só a categoria;
- tratar pergunta e documento de formas diferentes: a pergunta vai no formato
  `Instruct: …\nQuery: …`, que o Qwen3-Embedding espera, e o produto vai cru.

## Como rodar

Na raiz do repositório (o modelo ocupa 2,5 GB):

```bash
docker compose up -d --wait
docker compose exec ollama ollama pull qwen3-embedding:4b
docker compose exec postgres createdb -U postgres EmbeddingEF
docker compose exec -T postgres psql -U postgres -d EmbeddingEF < samples/02-product-search/sql/create_tables.sql
docker compose exec -T postgres psql -U postgres -d EmbeddingEF < samples/02-product-search/sql/insert_produtos.sql
dotnet run --project samples/02-product-search
```

Em outro terminal, gere os embeddings dos 20 produtos e faça uma pergunta:

```bash
curl -X POST localhost:5032/v1/seed
curl -X POST 'localhost:5032/v1/prompt?top=3' -H 'Content-Type: application/json' \
  -d '{"prompt":"notebook bom para jogos e também para programar"}'
```

## Saída esperada

O seed responde `{"seeded":20}`; rodando de novo, `{"seeded":0}`. A pergunta devolve, em ordem
(cada item traz também `category`, `summary` e `description`):

| `score` | `title` |
|---|---|
| 0.722 | ASUS ROG Zephyrus G14 - Ryzen 9, RTX 4060 |
| 0.642 | Acer Nitro 5 - Ryzen 7, RTX 3050 |
| 0.631 | Lenovo Legion Pro 5i - Intel i7, RTX 4060 |

## Rotas

| Método | Rota | |
|---|---|---|
| `POST` | `/v1/seed` | Gera embeddings para os produtos que ainda não têm (idempotente) |
| `POST` | `/v1/products` | Cria um produto e já gera o embedding |
| `POST` | `/v1/prompt?top=3` | Devolve os `top` produtos mais próximos da pergunta |

## Scripts SQL

| Arquivo | Quando usar |
|---|---|
| `create_tables.sql` | Banco novo |
| `insert_produtos.sql` | 20 produtos de exemplo |
| `insert_produtos_teste.sql` | Mais 60 produtos, para testar a busca com mais variedade |
| `rename_recomendations_to_recommendations.sql` | Banco criado antes da correção do nome da tabela |
| `add_product_id_to_recommendations.sql` | Banco antigo, ainda sem a coluna `product_id` |
