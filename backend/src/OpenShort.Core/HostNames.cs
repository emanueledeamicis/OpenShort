using System.Globalization;
using System.Text;

namespace OpenShort.Core;

// The form the host of a domain is stored in, and a request is looked up by: lower case, and a name
// with characters outside ASCII in its "xn--" form, which is what a browser sends
public static class HostNames
{
    private static readonly IdnMapping Idn = new();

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
