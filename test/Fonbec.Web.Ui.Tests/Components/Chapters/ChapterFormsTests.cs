using System.Security.Claims;
using Bunit;
using FluentAssertions;
using Fonbec.Web.Logic.Email;
using Fonbec.Web.Logic.Models.Chapters.Input;
using Fonbec.Web.Logic.Models.Results;
using Fonbec.Web.Logic.Services;
using Fonbec.Web.Ui.Components.Pages.Chapters;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;
using Fonbec.Web.Ui.Localization;
using MudBlazor;
using MudBlazor.Services;
using NSubstitute;
using Fonbec.Web.Ui.Components.NonPages.Selectors;

namespace Fonbec.Web.Ui.Tests.Components.Chapters;

public class ChapterFormsTests : BunitContext
{
    [Fact]
    public void CreatingChapterDefaultsToFirstProvisionedSenderDomain()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddMudServices();
        LocalizationSetup.AddFonbecLocalization(Services);
        Services.AddSingleton(new ProvisionedEmailDomains(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["Email:ProvisionedDomains:0"] = "fonbec.org" }).Build()));
        var auth = AddAuthorization();
        auth.SetAuthorized("Admin");
        auth.SetRoles("Admin");
        auth.SetPolicies(nameof(ChapterCreate));
        auth.SetClaims(new Claim(ClaimTypes.NameIdentifier, "2"));
        Services.AddSingleton(Substitute.For<IChapterService>());
        Render<MudPopoverProvider>();

        var page = Render<ChapterCreate>();

        page.FindComponent<ProvisionedDomainSelector>().Instance.Domain.Should().Be("fonbec.org");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EditingPreservesCurrentSenderUnlessExplicitlyChanged(bool changeSender)
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddMudServices();
        LocalizationSetup.AddFonbecLocalization(Services);
        Services.AddSingleton(new ProvisionedEmailDomains(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["Email:ProvisionedDomains:0"] = "fonbec.org" }).Build()));
        var auth = AddAuthorization();
        auth.SetAuthorized("Admin");
        auth.SetRoles("Admin");
        auth.SetPolicies(nameof(ChapterCreate));
        auth.SetClaims(new Claim(ClaimTypes.NameIdentifier, "2"));

        var chapters = Substitute.For<IChapterService>();
        chapters.GetChaptersForAdminListAsync().Returns(
        [
            new()
            {
                ChapterId = 7, ChapterName = "North", IsChapterActive = true,
                SenderEmailLocalPart = "notifications", SenderEmailDomain = "fonbec.org",
            },
        ]);
        chapters.UpdateChapterAsync(Arg.Any<UpdateChapterInputModel>()).Returns(new CrudResult(1));
        Services.AddSingleton(chapters);
        Render<MudPopoverProvider>();
        var dialogs = Render<MudDialogProvider>();
        var page = Render<ChaptersList>();

        page.WaitForElement("tbody tr td:last-child button").Click();
        dialogs.WaitForElement(".mud-dialog");
        var fields = dialogs.FindComponent<ProvisionedDomainSelector>();
        if (changeSender)
        {
            fields.FindComponent<MudTextField<string>>().Find("input").Input("documents");
        }
        else
        {
            var notesLabel = Services.GetRequiredService<IStringLocalizer<SharedResources>>()["AdditionalInformation"].Value;
            dialogs.FindComponents<MudTextField<string>>()
                .Single(field => field.Instance.Label == notesLabel).Find("input").Change("Updated notes");
        }

        var saveText = Services.GetRequiredService<MudLocalizer>()["MudDataGrid_Save"].Value;
        await dialogs.InvokeAsync(() => dialogs.FindAll("button")
            .Single(button => button.TextContent.Trim() == saveText)
            .ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()));

        await chapters.Received(1).UpdateChapterAsync(Arg.Is<UpdateChapterInputModel>(
            input => input.ChapterId == 7 && input.UpdatedById == 2
                     && input.SenderEmailLocalPart == (changeSender ? "documents" : "notifications")
                     && input.SenderEmailDomain == "fonbec.org"));
    }
}