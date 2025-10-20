namespace Simplz.Food.AI.Models;

public record ContextDocument(long DocumentId, string Source, int ChunkIndex, double Score, string Content);
