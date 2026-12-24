using Bunit;
using FluentAssertions;
using Fonbec.Web.Logic.Email;
using Fonbec.Web.Ui.Components.NonPages.Selectors;
using Fonbec.Web.Ui.Localization;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;

namespace Fonbec.Web.Ui.Tests.Components.Chapters;

public class SenderEmailFieldsTests : BunitContext
{
    public SenderEmailFieldsTests()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddMudServices();
        LocalizationSetup.AddFonbecLocalization(Services);
        Services.AddSingleton(new ProvisionedEmailDomains(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["Email:ProvisionedDomains:0"] = "fonbec.org",
                ["Email:ProvisionedDomains:1"] = "chapter-a.org",
            }).Build()));
        Render<MudPopoverProvider>();
    }

    [Fact]
    public void DisplaysCurrentSender_AndOffersOnlyProvisionedDomains()
    {
        var fields = Render<ProvisionedDomainSelector>(parameters => parameters
            .Add(p => p.LocalPart, "documents").Add(p => p.Domain, "fonbec.org"));

        fields.FindComponent<MudTextField<string>>().Find("input").GetAttribute("value").Should().Be("documents");
        fields.FindComponent<MudSelect<string>>().Find("input").GetAttribute("value").Should().Be("fonbec.org");
        fields.FindComponents<MudSelectItem<string>>().Select(item => item.Instance.Value)
            .Should().BeEquivalentTo(["fonbec.org", "chapter-a.org"]);
    }

    [Theory]
    [InlineData("", "fonbec.org")]
    [InlineData("has space", "fonbec.org")]
    [InlineData("documents", "other.org")]
    [InlineData("documents", "")]
    public async Task InvalidFieldsPreventFormValidation(string localPart, string domain)
    {
        var form = Render<MudForm>(parameters => parameters.AddChildContent<ProvisionedDomainSelector>(fields => fields
            .Add(p => p.LocalPart, localPart).Add(p => p.Domain, domain)));

        await form.InvokeAsync(() => form.Instance.ValidateAsync());

        form.Instance.IsValid.Should().BeFalse();
        form.Instance.Errors.Should().NotBeEmpty();
    }
}