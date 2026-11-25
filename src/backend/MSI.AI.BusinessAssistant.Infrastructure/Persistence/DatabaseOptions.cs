using System.ComponentModel.DataAnnotations;

namespace MSI.AI.BusinessAssistant.Infrastructure.Persistence;

/// <summary>Database settings. Bound from the "Database" section (env: Database__ConnectionString).</summary>
public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    [Required]
    public string ConnectionString { get; set; } = string.Empty;
}
