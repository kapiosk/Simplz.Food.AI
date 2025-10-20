namespace Simplz.Food.AI.Models;

public class QueryResponse
{
    public string Answer { get; set; } = string.Empty;

    public IReadOnlyList<ContextDocument> Contexts { get; set; } = Array.Empty<ContextDocument>();
}
