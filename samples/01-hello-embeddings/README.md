# 01 · Hello embeddings

O exemplo mínimo: manda três frases para o Ollama e mostra o tamanho do vetor de cada uma.

**O que ensina:** um embedding é só uma lista de números de tamanho fixo. Com o
`nomic-embed-text`, qualquer frase vira um vetor de 768 posições.

## Como rodar

Na raiz do repositório (o modelo ocupa 274 MB):

```bash
docker compose up -d --wait ollama
docker compose exec ollama ollama pull nomic-embed-text
dotnet run --project samples/01-hello-embeddings
```

## Saída esperada

Uma linha por frase, com o tamanho do vetor:

```
System.ReadOnlyMemory<Single>[768]
System.ReadOnlyMemory<Single>[768]
System.ReadOnlyMemory<Single>[768]
```

## Referência

[Vídeo sobre embeddings com Ollama](https://www.youtube.com/watch?v=RSpZ9y8JkzA)
