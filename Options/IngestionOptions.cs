namespace Simplz.Food.AI.Options;

public class IngestionOptions
{
    public string DocsPath { get; set; } = "Docs";

    public int MaxFiles { get; set; } = 4;

    public int MaxRowsPerFile { get; set; } = 64;

    public string[] IncludeFiles { get; set; } = Array.Empty<string>();

    public string[] ExcludeFiles { get; set; } = Array.Empty<string>();

    public bool RebuildOnStartup { get; set; }
}
