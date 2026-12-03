using System.Text.RegularExpressions;

namespace OpenShort.Core;

// The rule for the slug of a new link
public static class Slugs
{
    public const int MaxLength = 50;

    // A slug is one segment of the path of the short URL, and must reach its link as it is written:
    // "/" can never do it, "?", "#", a space or a letter with an accent only once they are encoded.
    // "." is left out because the name of a file can be served in place of the link. The set is kept
    // to the characters that need no thought: nothing else is allowed, "~" included
    public const string Pattern = "^[A-Za-z0-9_-]+$";

    private static readonly Regex Rule = new(Pattern, RegexOptions.CultureInvariant);

    // Links stored by a version before 0.4.1 may have other slugs: this does not tell whether a link exists
    public static bool IsValid(string slug)
    {
        // The whole slug: "$" alone also matches before a line feed at the end
        var match = Rule.Match(slug);
        return slug.Length <= MaxLength && match.Success && match.Length == slug.Length;
    }
}
