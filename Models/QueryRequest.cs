using System.ComponentModel.DataAnnotations;

namespace Simplz.Food.AI.Models;

public class QueryRequest
{
    [Required]
    public string Question { get; set; } = string.Empty;

    [Range(1, 20)]
    public int? Limit { get; set; }
}
