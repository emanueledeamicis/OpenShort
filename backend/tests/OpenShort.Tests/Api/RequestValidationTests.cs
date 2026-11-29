using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using OpenShort.Api.Controllers;
using OpenShort.Api.Validation;
using System.ComponentModel.DataAnnotations;

namespace OpenShort.Tests.Api;

// The limits declared on the request bodies, and the answer the API gives when one is not kept
[TestFixture]
public class RequestValidationTests
{
    [Test]
    public void CreateLinkDto_ShouldBeValid_AtTheMaximumLengths()
    {
        var dto = new CreateLinkDto
        {
            DestinationUrl = "https://example.com/" + new string('a', 2028),
            Slug = new string('a', 50),
            Title = new string('a', 100),
            Notes = new string('a', 500)
        };

        Validate(dto).Should().BeEmpty();
    }

    [Test]
    public void CreateLinkDto_ShouldNameEveryField_OverItsMaximumLength()
    {
        var dto = new CreateLinkDto
        {
            DestinationUrl = "https://example.com/" + new string('a', 2029),
            Slug = new string('a', 51),
            Title = new string('a', 101),
            Notes = new string('a', 501)
        };

        Validate(dto).Should().BeEquivalentTo("DestinationUrl", "Slug", "Title", "Notes");
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("promo")]
    [TestCase("Promo-2026_IT")]
    [TestCase("-")]
    [TestCase("_")]
    [TestCase("a-b_c-d_e-f_g-h_i-j_k-l_m-n_o-p_q-r_s-t_u-v_w-x_y-")]
    public void CreateLinkDto_ShouldAcceptASlug_MadeOfLettersDigitsHyphensAndUnderscores(string? slug)
    {
        Validate(new CreateLinkDto { DestinationUrl = "https://example.com/", Slug = slug }).Should().BeEmpty();
    }

    [TestCase(" ")]
    [TestCase("my slug")]
    [TestCase(" promo")]
    [TestCase("promo ")]
    [TestCase("promo\n")]
    [TestCase("a/b")]
    [TestCase("a?b")]
    [TestCase("a#b")]
    [TestCase("a.b")]
    [TestCase("a~b")]
    [TestCase("a+b")]
    [TestCase("a\tb")]
    [TestCase("a\nb")]
    [TestCase("\u212A")]
    [TestCase("\u0131")]
    [TestCase("a%20b")]
    [TestCase("promó")]
    [TestCase("ｐｒｏｍｏ")]
    [TestCase("١٢٣")]
    public void CreateLinkDto_ShouldRefuseASlug_WithAnyOtherCharacter(string slug)
    {
        Validate(new CreateLinkDto { DestinationUrl = "https://example.com/", Slug = slug }).Should().BeEquivalentTo("Slug");
    }

    [Test]
    public void CreateDomainDto_ShouldRefuseAHost_OverItsMaximumLength()
    {
        // Labels of 63 characters, the longest allowed
        var label = new string('a', 63);
        var longest = $"{label}.{label}.{label}.{new string('a', 61)}";
        longest.Length.Should().Be(253);

        Validate(new CreateDomainDto { Host = longest }).Should().BeEmpty();
        Validate(new CreateDomainDto { Host = longest + "a" }).Should().BeEquivalentTo("Host");
    }

    [TestCase("example.com")]
    [TestCase("short.example.com")]
    [TestCase("Short.Example.COM")]
    [TestCase("localhost")]
    [TestCase("my-server")]
    [TestCase("127.0.0.1")]
    [TestCase("192.168.1.10")]
    [TestCase("xn--mnchen-3ya.example")]
    [TestCase("a.b")]
    [TestCase("a")]
    [TestCase("3com.example")]
    [TestCase("my_host.example.com")]
    [TestCase("_dmarc.example.com")]
    [TestCase("0.0.0.0")]
    [TestCase("255.255.255.255")]
    [TestCase("1.2.3.4.example")]
    [TestCase("0x7f.example")]
    [TestCase("0X7F.example")]
    public void CreateDomainDto_ShouldAcceptAHost_ThatABrowserCanAskFor(string host)
    {
        Validate(new CreateDomainDto { Host = host }).Should().BeEmpty();
    }

    [TestCase("")]
    [TestCase(" ")]
    [TestCase("example.com:8080")]
    [TestCase("127.0.0.1:18280")]
    [TestCase("https://example.com")]
    [TestCase("example.com/")]
    [TestCase("example.com/path")]
    [TestCase("example.com?x=1")]
    [TestCase("user@example.com")]
    [TestCase(" example.com")]
    [TestCase("example.com ")]
    [TestCase("example.com\n")]
    [TestCase("exa mple.com")]
    [TestCase("example.com.")]
    [TestCase(".example.com")]
    [TestCase("example..com")]
    [TestCase("-example.com")]
    [TestCase("example-.com")]
    [TestCase("münchen.example")]
    [TestCase("ｅｘａｍｐｌｅ.com")]
    [TestCase("[::1]")]
    [TestCase("::1")]
    [TestCase("*.example.com")]
    public void CreateDomainDto_ShouldRefuseAHost_ThatNoRequestCanMatch(string host)
    {
        Validate(new CreateDomainDto { Host = host }).Should().BeEquivalentTo("Host");
    }

    // A browser turns these into an IPv4 address written in full, or refuses them: no request carries them
    [TestCase("127.1")]
    [TestCase("12345")]
    [TestCase("256.1.1.1")]
    [TestCase("999.999.999.999")]
    [TestCase("1.2.3.4.5")]
    [TestCase("1.2.3")]
    [TestCase("017.0.0.1")]
    [TestCase("127.0.0.01")]
    [TestCase("example.123")]
    [TestCase("example.0x7f")]
    [TestCase("0x7f.0.0.1")]
    [TestCase("0X7F000001")]
    [TestCase("0x")]
    [TestCase("example.0x")]
    [TestCase("127.0.0.1\n")]
    public void CreateDomainDto_ShouldRefuseAHost_EndingWithANumber_UnlessItIsAnIpv4AddressWrittenInFull(string host)
    {
        Validate(new CreateDomainDto { Host = host }).Should().BeEquivalentTo("Host");
    }

    [Test]
    public void CreateDomainDto_ShouldRefuseAHost_WithALabelOverSixtyThreeCharacters()
    {
        Validate(new CreateDomainDto { Host = new string('a', 63) + ".example.com" }).Should().BeEmpty();
        Validate(new CreateDomainDto { Host = new string('a', 64) + ".example.com" }).Should().BeEquivalentTo("Host");
    }

    [Test]
    public void Build_ShouldPutTheMessagesInTheDetail()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddControllers();
        var httpContext = new DefaultHttpContext { RequestServices = services.BuildServiceProvider() };
        var modelState = new ModelStateDictionary();
        modelState.AddModelError("Title", "The field Title must be a string with a maximum length of 100.");
        modelState.AddModelError("Notes", "The field Notes must be a string with a maximum length of 500.");
        var context = new ActionContext(httpContext, new RouteData(), new ActionDescriptor(), modelState);

        var result = ValidationProblemResponse.Build(context);

        var badRequest = result.Should().BeOfType<BadRequestObjectResult>().Subject;
        var problem = badRequest.Value.Should().BeOfType<ValidationProblemDetails>().Subject;
        problem.Status.Should().Be(StatusCodes.Status400BadRequest);
        problem.Errors.Keys.Should().BeEquivalentTo("Title", "Notes");
        problem.Detail.Should().Be(
            "The field Notes must be a string with a maximum length of 500. " +
            "The field Title must be a string with a maximum length of 100.");
    }

    private static IEnumerable<string> Validate(object dto)
    {
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(dto, new ValidationContext(dto), results, validateAllProperties: true);
        return results.SelectMany(result => result.MemberNames);
    }
}
