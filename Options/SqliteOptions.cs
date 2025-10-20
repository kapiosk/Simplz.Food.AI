namespace Simplz.Food.AI.Options;

public class SqliteOptions
{
    public string DatabasePath { get; set; } = "data/food.db";

    public string? SqliteVecPath { get; set; }

    public int EmbeddingDimensions { get; set; } = 384;
}
