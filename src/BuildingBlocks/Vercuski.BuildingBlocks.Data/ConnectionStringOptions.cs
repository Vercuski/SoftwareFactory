using System.ComponentModel.DataAnnotations;

namespace Vercuski.BuildingBlocks.Data;

/// <summary>
/// The connection strings of the read and write sides, bound from the <c>ConnectionStrings</c>
/// configuration section. Both are required, and can point at the same database.
/// </summary>
public sealed class ConnectionStringOptions
{
    /// <summary>The configuration section the options are bound from.</summary>
    public const string SectionName = "ConnectionStrings";

    /// <summary>Gets or sets the connection string of the read (query) database.</summary>
    [Required]
    public string QueryDbConnection { get; set; } = null!;

    /// <summary>Gets or sets the connection string of the write (command) database.</summary>
    [Required]
    public string CommandDbConnection { get; set; } = null!;
}
