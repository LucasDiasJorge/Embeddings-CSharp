using Pgvector;

namespace ProductSearch.Models;

public class Recommendation
{
    public int Id { get; set; }
    public int? ProductId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public Vector Embedding { get; set; } = null!;
}
