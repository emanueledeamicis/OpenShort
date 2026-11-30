using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace OpenShort.Core;

// The form the host of a domain is stored in, and a request is looked up by: lower case, and a name
// with characters outside ASCII in its "xn--" form, which is what a browser sends
public static class HostNames
{
    // The longest name the DNS allows
    public const int MaxLength = 253;

    // A label of a name: at most 63 characters, never a hyphen at its ends
    private const string Label = "[A-Za-z0-9_]([A-Za-z0-9_-]{0,61}[A-Za-z0-9_])?";
    private const string Octet = "(25[0-5]|2[0-4][0-9]|1[0-9]{2}|[1-9]?[0-9])";

    // A browser reads a host whose last label is a number as an IPv4 address, in any of its
    // short, octal or hexadecimal forms, and sends it written in full
    private const string EndsWithANumber = @"(.*\.)?([0-9]+|0[xX][0-9A-Fa-f]*)$";

    // A short link is found by the host the visitor asks for, without the port: a host is stored
    // the way a browser sends it. Labels of letters, digits, hyphens and underscores, separated by
    // dots: a domain name, "localhost" or the name of a machine. Or an IPv4 address written in
    // full. A port, a scheme or a path make a domain that no request matches. A name with letters
    // outside ASCII goes in its "xn--" form
    public const string Pattern =
        "^((?!" + EndsWithANumber + ")" + Label + @"(\." + Label + ")*|" + Octet + @"(\." + Octet + "){3})$";

    private static readonly Regex Rule = new(Pattern, RegexOptions.CultureInvariant);
    private static readonly IdnMapping Idn = new();

    // Whether a request can ask for the host: the rule for the host of a new domain
    public static bool IsValid(string host)
    {
        if (host.Length > MaxLength)
        {
            return false;
        }

        // The whole host, as the validation of a request body does: "$" alone also matches before a
        // line feed at the end
        var match = Rule.Match(host);
        return match.Success && match.Length == host.Length;
    }

    // False when the host has characters outside ASCII and cannot be written in the "xn--" form:
    // stored is then the host in lower case
    public static bool TryGetStoredForm(string host, out string stored)
    {
        stored = host.ToLowerInvariant();
        if (Ascii.IsValid(stored))
        {
            return true;
        }

        try
        {
            stored = Idn.GetAscii(stored).ToLowerInvariant();
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    // The host as a person reads it: a name in its "xn--" form with its own characters
    public static string GetDisplayForm(string host)
    {
        try
        {
            return Idn.GetUnicode(host);
        }
        catch (ArgumentException)
        {
            return host;
        }
    }
}
