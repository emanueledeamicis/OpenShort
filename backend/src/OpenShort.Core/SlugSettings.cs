namespace OpenShort.Core;

/// <summary>
/// Configuration options for slug generation.
/// </summary>
public class SlugSettings
{
    /// <summary>
    /// Length of auto-generated slugs (default: 6).
    /// </summary>
    public int Length { get; set; } = 6;
}
