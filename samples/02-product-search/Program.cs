

using Microsoft.EntityFrameworkCore;
using Microsoft.SemanticKernel.Embeddings;
using ProductSearch.Data;
using ProductSearch.Models;
using ProductSearch.ViewModels;
using OllamaSharp;
using Pgvector;
using Pgvector.EntityFrameworkCore;

const string QueryInstruction =
    "Dada uma pergunta de um cliente, recupere os produtos do catálogo que atendem ao que ele procura.";

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(connectionString, o => o.UseVector()));

builder.Services.AddTransient<OllamaApiClient>(x => new OllamaApiClient(
    uriString: "http://localhost:11434",
    // qualidade de output depende do modelo, n inventa de modelo 300m
    defaultModel: "qwen3-embedding:4b"
));

builder.Services.AddOpenApi();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.MapGet("/", () => "Hello World!");

app.MapPost("/v1/seed", async (AppDbContext context, OllamaApiClient ollama) =>
{
    // Só embeda produtos que ainda não têm recomendação, pra rodar o seed várias vezes sem duplicar.
    var pendingProducts = await context.Products
        .Where(p => !context.Recommendations.Any(r => r.ProductId == p.Id))
        .ToListAsync();

    foreach (var product in pendingProducts)
    {
        var recommendation = await CreateRecommendationAsync(product, ollama);
        await context.Recommendations.AddAsync(recommendation);
    }
    await context.SaveChangesAsync();

    return Results.Ok(new { seeded = pendingProducts.Count });
});

app.MapPost("/v1/products", async (AppDbContext context, OllamaApiClient ollama, CreateProductViewModel product) =>
{
    if (string.IsNullOrWhiteSpace(product.Title) || string.IsNullOrWhiteSpace(product.Category))
    {
        return Results.BadRequest("Title e Category são obrigatórios.");
    }

    var newProduct = new Product
    {
        Title = product.Title,
        Category = product.Category,
        Summary = product.Summary,
        Description = product.Description
    };

    await context.Products.AddAsync(newProduct);
    await context.SaveChangesAsync(); // precisa do Id gerado antes de vincular a recomendação

    var recommendation = await CreateRecommendationAsync(newProduct, ollama);
    await context.Recommendations.AddAsync(recommendation);
    await context.SaveChangesAsync();

    return Results.Ok(recommendation);
});

app.MapPost("/v1/prompt", async (QuestionViewModel question, AppDbContext context, OllamaApiClient ollama, int top = 3) =>
{
    if (string.IsNullOrWhiteSpace(question.Prompt))
    {
        return Results.BadRequest("Prompt é obrigatório.");
    }

    var service = ollama.AsTextEmbeddingGenerationService();
    // Formato que o Qwen3-Embedding espera, e só na pergunta: o texto do produto vai cru.
    var instructedPrompt = $"Instruct: {QueryInstruction}\nQuery: {question.Prompt}";
    var embeddings = await service.GenerateEmbeddingAsync(instructedPrompt);
    var queryVector = new Vector(embeddings.ToArray());

    var recommendations = await context.Recommendations
        .AsNoTracking()
        .Join(context.Products, r => r.ProductId, p => p.Id, (r, p) => new { r, p })
        .OrderBy(x => x.r.Embedding.CosineDistance(queryVector))
        .Take(top)
        .Select(x => new
        {
            x.r.Title,
            x.r.Category,
            x.p.Summary,
            x.p.Description,
            Score = 1 - x.r.Embedding.CosineDistance(queryVector)
        })
        .ToListAsync();

    return Results.Ok(recommendations);
});

app.Run();

// Texto usado para gerar o embedding: combina título, categoria, resumo e descrição
// pra dar mais sinal semântico do que só a categoria (várias categorias se repetem entre produtos).
static string BuildEmbeddingText(Product product) =>
    $"{product.Title}\nCategoria: {product.Category}\n{product.Summary}\n{product.Description}";

static async Task<Recommendation> CreateRecommendationAsync(Product product, OllamaApiClient ollama)
{
    var service = ollama.AsTextEmbeddingGenerationService();
    var embeddings = await service.GenerateEmbeddingAsync(BuildEmbeddingText(product));

    return new Recommendation
    {
        ProductId = product.Id,
        Title = product.Title,
        Category = product.Category,
        Embedding = new Vector(embeddings)
    };
}
