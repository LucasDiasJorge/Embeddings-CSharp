# API do Inventory

Veja também: [arquitetura](architecture.md) · [busca semântica](semantic-search.md)

## Localizações

| Método | Rota | |
|---|---|---|
| `POST` | `/v1/locations` | Cadastra (código único, hierarquia opcional via `parentId`) |
| `GET` | `/v1/locations` | Lista |
| `GET` | `/v1/locations/{id}` | Detalha |
| `PATCH` | `/v1/locations/{id}` | Renomeia |
| `POST` | `/v1/locations/{id}/deactivate` | Desativa (409 se ainda houver itens) |
| `GET` | `/v1/locations/{id}/items` | O que o sistema acredita estar aqui |

## Itens

| Método | Rota | |
|---|---|---|
| `POST` | `/v1/items` | Registra |
| `GET` | `/v1/items?sku=&locationId=&status=&search=` | Busca por filtros |
| `GET` | `/v1/items/{id}` · `/v1/items/by-sku/{sku}` | Detalha |
| `POST` | `/v1/items/{id}/move` | Movimenta |
| `PATCH` | `/v1/items/{id}` | Atualiza nome e descrição |
| `POST` | `/v1/items/{id}/retire` | Dá baixa |
| **`GET`** | **`/v1/items/{id}/history`** | **A vida inteira do item, narrada** |

## Contagem de inventário (a auditoria)

| Método | Rota | |
|---|---|---|
| `POST` | `/v1/inventory-counts` | Abre e **congela** os esperados |
| `GET` | `/v1/inventory-counts?locationId=&status=` | Lista |
| `GET` | `/v1/inventory-counts/{id}` | Estado ao vivo: pendentes / confirmados / inesperados |
| `POST` | `/v1/inventory-counts/{id}/scans` | Registra leitura (por `sku` ou `itemId`) — idempotente |
| `DELETE` | `/v1/inventory-counts/{id}/scans/{itemId}` | Desfaz leitura |
| `POST` | `/v1/inventory-counts/{id}/close` | **Fecha e aplica o veredito** |
| `POST` | `/v1/inventory-counts/{id}/cancel` | Cancela sem tocar em nada |
| `GET` | `/v1/inventory-counts/{id}/report` | Relatório (recalculável para sempre) |

## Insights e busca semântica

| Método | Rota | |
|---|---|---|
| `GET` | `/v1/items/{id}/insights` | Estatística do razão — **funciona sem embedding** |
| `POST` | `/v1/insights/items/search` | **Encontra itens por prompt** |
| `POST` | `/v1/insights/search` | Busca no nível do evento |
| `POST` | `/v1/insights/reindex` | Reconstrói o índice a partir do razão |

## Fluxo completo de uma auditoria

```bash
# 1. localização e itens
curl -X POST localhost:5180/v1/locations -H 'Content-Type: application/json' \
  -d '{"code":"ALM-A3","name":"Almoxarifado Central A3"}'

curl -X POST localhost:5180/v1/items -H 'Content-Type: application/json' \
  -d '{"sku":"PAT-001","name":"Notebook Dell Latitude 5440","locationId":"<id>","actor":"lucas"}'

# 2. o auditor abre a contagem — os esperados ficam congelados aqui
curl -X POST localhost:5180/v1/inventory-counts -H 'Content-Type: application/json' \
  -d '{"locationId":"<id>","auditor":"Ana, auditoria interna"}'

# 3. bipa o que encontra (idempotente; item inesperado é aceito de propósito)
curl -X POST localhost:5180/v1/inventory-counts/<count>/scans -H 'Content-Type: application/json' \
  -d '{"sku":"PAT-001"}'

# 4. fecha: aplica o veredito e escreve tudo no razão
curl -X POST localhost:5180/v1/inventory-counts/<count>/close
```

O fechamento devolve `accuracy` (confirmados ÷ esperados), a lista de faltantes e a de
realocados. E, para cada item envolvido, uma nova linha no razão explicando o porquê.

## Configuração

A API responde em `http://localhost:5180`, com o OpenAPI em `/openapi/v1.json` (só em desenvolvimento).

A connection string padrão, em `src/Inventory.Api/appsettings.json`, é a do `compose.yaml`. Para usar
outro banco, prefira [User Secrets](https://learn.microsoft.com/aspnet/core/security/app-secrets)
ou variável de ambiente:

```bash
ConnectionStrings__DefaultConnection="Host=localhost;Port=5432;Database=Inventory;Username=postgres;Password=postgres" \
  dotnet run --project src/Inventory.Api
```

Em desenvolvimento, `Database:AutoCreate: true` já cria tudo via `EnsureCreated` no startup.
Fora dele, crie o schema com [`schema.sql`](../src/Inventory.Infrastructure/sql/schema.sql):

```bash
docker compose exec -T postgres psql -U postgres -d Inventory < src/Inventory.Infrastructure/sql/schema.sql
```
