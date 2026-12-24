using System.ComponentModel.DataAnnotations;
using FluentAssertions;
using Fonbec.Web.Logic.Email;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace Fonbec.Web.Logic.Tests.Email;

public class ChapterSenderAddressTests
{
    [Fact]
    public void DomainsIgnoreDuplicatesAndCase_AndRejectUnprovisionedSenders()
    {
        var domains = CreateDomains("fonbec.org", "FONBEC.ORG", "chapter-a.org");

        domains.Domains.Should().BeEquivalentTo(["fonbec.org", "chapter-a.org"]);
        domains.BuildAddress("documents", "FONBEC.ORG").Should().Be("documents@FONBEC.ORG");
        var invalid = () => domains.BuildAddress("documents", "other.org");
        invalid.Should().Throw<ValidationException>();
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("fonbec")]
    [InlineData("https://fonbec.org")]
    [InlineData("-fonbec.org")]
    [InlineData("fonbec..org")]
    [InlineData("fonbec.org.")]
    [InlineData("fonbec.org ")]
    public void InvalidDomainConfigurationIsRejected(string domain)
    {
        var invalid = () => CreateDomains(domain);
        invalid.Should().Throw<InvalidOperationException>().WithMessage("*Email:ProvisionedDomains*");
    }

    [Fact]
    public void MissingDomainsAndInvalidMigrationDefaultsAreRejected()
    {
        var missing = () => CreateDomains();
        missing.Should().Throw<InvalidOperationException>();
        var invalidDefault = () => new ProvisionedEmailDomains(new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Email:ProvisionedDomains:0"] = "fonbec.org",
                ["Email:DefaultSenderAddress"] = "notifications@other.org",
            }).Build());
        invalidDefault.Should().Throw<InvalidOperationException>().WithMessage("*Email:DefaultSenderAddress*");
    }

    [Theory]
    [InlineData("")]
    [InlineData("has space")]
    [InlineData("other@address")]
    [InlineData(".documents")]
    [InlineData("documents.")]
    [InlineData("two..dots")]
    [InlineData("Name <documents>")]
    [InlineData("documents\r\nBcc:recipient")]
    public void InvalidLocalPartsAreRejected(string localPart)
    {
        var invalid = () => CreateDomains("fonbec.org").BuildAddress(localPart, "fonbec.org");
        invalid.Should().Throw<ValidationException>();
    }

    [Fact]
    public void SenderLengthLimitsAreEnforced()
    {
        var domains = CreateDomains("fonbec.org");
        var tooLong = () => domains.BuildAddress(new string('a', 65), "fonbec.org");
        tooLong.Should().Throw<ValidationException>();
        domains.BuildAddress(new string('a', 64), "fonbec.org").Should().StartWith(new string('a', 64));
    }

    [Fact]
    public void LookupUpdatesAndDeletionNeverReturnAnotherChaptersAddress()
    {
        var domains = CreateDomains("fonbec.org");
        var provider = new ChapterSenderAddressProvider(domains, NullLogger<ChapterSenderAddressProvider>.Instance);
        provider.SetSenderAddress(1, "north@fonbec.org");
        provider.SetSenderAddress(2, "south@fonbec.org");
        provider.GetSenderAddress(1).Should().Be("north@fonbec.org");
        provider.GetSenderAddress(2).Should().Be("south@fonbec.org");
        provider.SetSenderAddress(1, "documents@fonbec.org");
        provider.GetSenderAddress(1).Should().Be("documents@fonbec.org");
        provider.RemoveChapter(1);

        var missing = () => provider.GetSenderAddress(1);
        missing.Should().Throw<InvalidOperationException>().WithMessage("*chapter 1*");
        provider.GetSenderAddress(2).Should().Be("south@fonbec.org");
    }

    [Fact]
    public async Task ConcurrentReadsAndUpdatesAreSafe()
    {
        var domains = CreateDomains("fonbec.org");
        var provider = new ChapterSenderAddressProvider(domains, NullLogger<ChapterSenderAddressProvider>.Instance);
        provider.SetSenderAddress(1, "first@fonbec.org");

        await Task.WhenAll(Enumerable.Range(0, 50).Select(index => Task.Run(() =>
        {
            provider.SetSenderAddress(1, index % 2 == 0 ? "first@fonbec.org" : "second@fonbec.org");
            provider.GetSenderAddress(1).Should().BeOneOf("first@fonbec.org", "second@fonbec.org");
        }, TestContext.Current.CancellationToken)));
    }

    private static ProvisionedEmailDomains CreateDomains(params string[] domains) =>
        new(new ConfigurationBuilder().AddInMemoryCollection(
            domains.Select((domain, index) => new KeyValuePair<string, string?>(
                $"Email:ProvisionedDomains:{index}", domain))).Build());
}