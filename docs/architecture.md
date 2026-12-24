# Arquitetura do Inventory

API em .NET 10 para controle de **ativos serializados**: cada item é uma peça física única,
está em exatamente uma localização por vez, e toda mudança de estado deixa rastro.
Em cima desse rastro há duas coisas: uma **auditoria de inventário** (contagem) que corrige o
sistema a partir do mundo real, e uma **busca semântica** que responde perguntas em linguagem
natural sobre a vida dos itens, via Ollama + pgvector.

Arquitetura **ports and adapters** (hexagonal), com a regra de dependência garantida pelo
compilador, não por convenção.

Veja também: [busca semântica](semantic-search.md) · [API](api.md)

## Vocabulário

Os conceitos de auditoria e inventário têm nomes consagrados. O código adota esse vocabulário,
que é o mesmo dos sistemas de WMS/ERP com que a API pode ser integrada:

| Conceito | Nome no código | Nome no mercado (PT / EN) |
|---|---|---|
| A rodada de auditoria numa localização | `InventoryCount` | Contagem de inventário / *Inventory Count*, *Cycle Count*, *Stock Take* |
| Quem executa | `Auditor` (campo) | Auditor / *Counter* |
| O que o sistema achava que estava lá | `ExpectedItem` | Saldo esperado / *Expected*, *Book quantity* |
| O que o auditor leu | `CountScan` | Leitura / *Scan*, *Count line* |
| O confronto entre os dois | `CountReconciliation` | Reconciliação / *Reconciliation*, *Variance* |
| O acerto gerado no fechamento | `MovementReason.CountReconciliation` | Acerto de inventário / *Adjustment* |
| A linha do tempo do item | `ItemLedgerEntry` | Razão do item / *Item Ledger Entry* |

O termo que nomeia a funcionalidade inteira é **Contagem de Inventário**
(*Inventory Count*). "Inventário rotativo" (*cycle count*) é o caso específico de contar
uma localização por vez em ciclos, que é exatamente o que esta API faz.

## O modelo de domínio em cinco frases

1. Um **Item** é um ativo físico único, com etiqueta (`Sku`), e está em **uma** `Location`.
2. Toda transição de estado do item escreve uma linha no **razão** (`ItemLedgerEntry`), que é *append-only*.
3. Uma **contagem** abre numa localização e **congela** a lista de itens que o sistema acredita estarem lá.
4. Ao fechar, a contagem devolve o veredito: **confirmados**, **faltantes**, **inesperados**.
5. O caso de uso aplica o veredito: confirmados renovam a confiança, faltantes viram `Missing`,
   inesperados são **realocados** — e cada consequência vira mais uma linha no razão.

O passo 2 é o que torna o passo seguinte possível: **você não consegue movimentar um item
sem deixar rastro**, porque não existe setter público que mude estado sem gravar razão.

## Estrutura e regra de dependência

```
.
├── src/
│   ├── Inventory.Domain/          # o hexágono — ZERO dependências
│   │   ├── Items/                 #   Item, Sku, ItemLedgerEntry, MovementReason
│   │   ├── Locations/             #   Location, LocationCode
│   │   └── Counting/              #   InventoryCount, CountReconciliation
│   ├── Inventory.Application/     # casos de uso + definição das portas dirigidas
│   │   ├── Contracts/             #   comandos e DTOs — servem também de contrato HTTP
│   │   ├── Ports/Driven/          #   o que a aplicação precisa (IItemRepository, ...)
│   │   ├── Services/              #   os casos de uso
│   │   └── Narration/             #   ItemNarrator — fatos → português
│   ├── Inventory.Infrastructure/  # adaptadores dirigidos
│   │   ├── Persistence/           #   EF Core + Postgres
│   │   ├── Embeddings/            #   Ollama + pgvector (e o adaptador no-op)
│   │   └── sql/                   #   schema.sql, schema_embeddings.sql
│   └── Inventory.Api/             # adaptador dirigente: HTTP
└── tests/Inventory.Tests/         # domínio, casos de uso (fakes) e mapeamento EF
```

A regra de dependência é **verificada pelo compilador**: `Inventory.Domain.csproj` não
referencia nada. Um `using Microsoft.EntityFrameworkCore` dentro do domínio quebra o build.

```
        HTTP (Inventory.Api)
              │  chama
              ▼
   ┌─────────────────────────┐
   │  ┌───────────────────┐  │   ItemService, InventoryCountService,
   │  │  Application      │  │   LocationService, ItemInsightService
   │  │  ┌─────────────┐  │  │
   │  │  │   Domain    │  │  │   Item, Location, InventoryCount — regra pura
   │  │  └─────────────┘  │  │
   │  └───────────────────┘  │
   │  Ports/Driven           │   IItemRepository, IClock, IItemNarrativeIndex
   └─────────────────────────┘
              │  implementado por
              ▼
   Postgres/EF · Ollama+pgvector · SystemClock   (Inventory.Infrastructure)
```

A inversão de dependência mora no lado **dirigido**, que é onde ela paga: a aplicação
declara `IItemRepository` e a Infrastructure é quem se encaixa. Do lado dirigente não há
interface — a API depende das classes de caso de uso direto, porque uma interface com uma
implementação só não desacopla nada quando ninguém pode depender do projeto da API mesmo.

## Decisões de projeto

**Ledger append-only em vez de log de auditoria opcional.** O razão *é* o modelo, não um
efeito colateral. `IItemLedgerRepository` não tem `Update` nem `Delete` — a ausência é o contrato.

**Esperados congelados na abertura da contagem.** Se fossem avaliados no fechamento, alguém
movimentando itens durante a auditoria mudaria o que o auditor deveria ter encontrado.
Existe teste cobrindo exatamente isso.

**O comando do caso de uso é o corpo da requisição.** Não existe um `RegisterItemRequest`
no adaptador HTTP que copie campo a campo para um `RegisterItemCommand`: o endpoint recebe
o comando direto. A regra que mantém isso honesto é que **comando carrega só o que vem no
corpo** — `Guid` cru, nada de identificador tipado — enquanto o id do recurso alvo vem da
rota e entra como parâmetro do método: `MoveAsync(ItemId id, MoveItemCommand command)`.
O preço é que mudar o JSON passa a mexer no projeto da aplicação; em troca somem dez
records e o mapeamento inteiro entre eles.

**`DomainException` → 422, `Result<T>` → 400/404/409.** Violação de invariante (movimentar
item baixado) é 422: a requisição foi entendida, a operação é que contradiz o estado do
mundo. Falha esperada de caso de uso (item não existe) volta como `Result` tipado. Todo
erro traz um `code` estável no corpo.

**Identificadores tipados (`ItemId`, `LocationId`).** `Guid` e `Guid` são intercambiáveis
para o compilador; `ItemId` e `LocationId` não. Num domínio que passa os dois lado a lado
o tempo todo, isso pega bugs em tempo de compilação. O custo é um conversor por tipo,
registrado uma vez em `ConfigureConventions`.

**Índice semântico em `DbContext` separado.** Assim o inventário não passa a exigir a
extensão `vector`, a dimensão do vetor pode vir de configuração sem contaminar o modelo
principal, e o índice pode morar em outro banco. Como consequência, o `IModelCacheKeyFactory`
inclui a dimensão — sem isso, o primeiro contexto criado no processo ditaria a dimensão de
todos os outros.

**Contagem única por localização, garantida no banco.** A checagem na aplicação não resolve
duas requisições simultâneas; o índice parcial `WHERE status = 0` resolve.

## Testes

```bash
dotnet test                                  # tudo
dotnet test --filter Category!=Integration   # só os que não precisam de infraestrutura
dotnet test --filter Category=Integration    # o caminho real: Postgres + Ollama + pgvector
```

**41 testes de unidade** cobrem domínio, casos de uso e mapeamento EF sem banco, sem Docker
e sem Ollama — o argumento prático da arquitetura: os casos de uso *reais* rodam contra
fakes de ~150 linhas (`tests/Inventory.Tests/Fakes/`).

**1 teste de integração** exercita a pilha inteira com as peças de verdade: cria um banco
temporário, roda uma auditoria completa e pergunta *"qual equipamento de informática
desapareceu do estoque?"* — texto que não compartilha nenhuma palavra com a narrativa
gravada ("Notebook Dell Latitude 5440 … não foi encontrado"). Se o notebook vier na frente
da cadeira, foi o embedding trabalhando. Sem Postgres ou Ollama no ar, ele aparece como
**ignorado**, com o motivo. Ele usa a credencial do `compose.yaml`; para apontar para outro
Postgres, defina `INVENTORY_TEST_POSTGRES`:

```bash
INVENTORY_TEST_POSTGRES="Host=localhost;Port=5432;Username=postgres;Password=postgres" \
  dotnet test --filter Category=Integration
```

## Próximos passos naturais

- **Autenticação**: hoje `actor` e `auditor` são strings vindas do cliente. Em produção
  devem vir do token, não do corpo da requisição.
- **Contagem por múltiplas localizações** numa rodada só (hoje é uma por vez).
- **Alertas** em cima do que `GET /insights` já calcula: item sem confirmação há N dias,
  item que sumiu e reapareceu mais de N vezes.
- **Reranking** dos resultados semânticos com um cross-encoder, se o volume justificar.
