using System.Text.Json;
using FluentAssertions;
using OpenShort.Core;

namespace OpenShort.Tests;

[TestFixture]
public class HostNamesTests
{
    // The same cases as the "Add New Domain" form and the API: see the "about" of the file
    private static readonly JsonElement HostCases = JsonDocument.Parse(
        File.ReadAllText(Path.Combine(TestContext.CurrentContext.TestDirectory, "testdata", "domain-hosts.json"))).RootElement;

    private static IEnumerable<string> AcceptedHosts() => HostCases.GetProperty("accepted").EnumerateArray().Select(host => host.GetString()!);
    private static IEnumerable<string> RefusedHosts() => HostCases.GetProperty("refused").EnumerateArray().Select(host => host.GetString()!);

    // What the form sends for a bare host typed with characters outside ASCII
    private static IEnumerable<TestCaseData> HostsTheFormConverts() => HostCases.GetProperty("form").EnumerateArray()
        .Select(pair => (Typed: pair.GetProperty("typed").GetString()!, Host: pair.GetProperty("host").GetString()!))
        .Where(pair => !pair.Typed.Contains('/') && !pair.Typed.EndsWith('。') && pair.Typed.Trim() == pair.Typed && !pair.Typed.EndsWith('.'))
        .Select(pair => new TestCaseData(pair.Typed, pair.Host));

    [TestCaseSource(nameof(AcceptedHosts))]
    public void IsValid_ShouldBeTrue_ForAHostABrowserCanAskFor(string host)
    {
        HostNames.IsValid(host).Should().BeTrue();
    }

    [TestCaseSource(nameof(RefusedHosts))]
    public void IsValid_ShouldBeFalse_ForAHostNoRequestCanMatch(string host)
    {
        HostNames.IsValid(host).Should().BeFalse();
    }

    [TestCaseSource(nameof(HostsTheFormConverts))]
    public void TryGetStoredForm_ShouldGiveTheHostTheFormSends(string typed, string host)
    {
        HostNames.TryGetStoredForm(typed, out var stored).Should().BeTrue();
        stored.Should().Be(host);
    }

    [TestCase("example.com", "example.com")]
    [TestCase("Short.Example.COM", "short.example.com")]
    [TestCase("xn--mnchen-3ya.example", "xn--mnchen-3ya.example")]
    [TestCase("XN--MNCHEN-3YA.Example", "xn--mnchen-3ya.example")]
    [TestCase("münchen.example", "xn--mnchen-3ya.example")]
    [TestCase("MÜNCHEN.example", "xn--mnchen-3ya.example")]
    // The same name with the accent as a separate character
    [TestCase("münchen.example", "xn--mnchen-3ya.example")]
    // As browsers do: the sharp s stays a letter of its own
    [TestCase("straße.example", "xn--strae-oqa.example")]
    [TestCase("short.münchen.example", "short.xn--mnchen-3ya.example")]
    [TestCase("127.0.0.1", "127.0.0.1")]
    [TestCase("", "")]
    public void TryGetStoredForm_ShouldGiveTheLowerCaseAsciiForm(string host, string expected)
    {
        HostNames.TryGetStoredForm(host, out var stored).Should().BeTrue();
        stored.Should().Be(expected);
    }

    [Test]
    public void TryGetStoredForm_ShouldBeFalse_WhenTheHostHasNoAsciiForm()
    {
        // A label that is too long once written in the "xn--" form
        var host = new string('Ü', 70) + ".example";

        HostNames.TryGetStoredForm(host, out var stored).Should().BeFalse();
        stored.Should().Be(host.ToLowerInvariant());
    }

    [TestCase("xn--mnchen-3ya.example", "münchen.example")]
    [TestCase("example.com", "example.com")]
    // Not a name in the "xn--" form: shown as it is
    [TestCase("xn--zzzz--.example", "xn--zzzz--.example")]
    public void GetDisplayForm_ShouldGiveTheHostWithItsOwnCharacters(string host, string expected)
    {
        HostNames.GetDisplayForm(host).Should().Be(expected);
    }
}
