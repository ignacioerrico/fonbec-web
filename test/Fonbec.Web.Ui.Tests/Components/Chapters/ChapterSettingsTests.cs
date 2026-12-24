using System.Security.Claims;
using Bunit;
using FluentAssertions;
using Fonbec.Web.DataAccess.Entities.Enums;
using Fonbec.Web.Logic.Email;
using Fonbec.Web.Logic.Services;
using Fonbec.Web.Ui.Components.Pages.Chapters;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using NSubstitute;

namespace Fonbec.Web.Ui.Tests.Components.Chapters;

public class ChapterSettingsTests : BunitContext
{
    [Fact]
    public void EmailSenderIsDisplayedAsReadOnly()
    {
        JSInterop.Mode = JSRuntimeMode.Loose;
        Services.AddMudServices();
        Fonbec.Web.Ui.Localization.LocalizationSetup.AddFonbecLocalization(Services);
        var auth = AddAuthorization();
        auth.SetAuthorized("Manager");
        auth.SetRoles("Manager");
        auth.SetPolicies(nameof(ChapterSettings));
        auth.SetClaims(
            new Claim(ClaimTypes.NameIdentifier, "2"),
            new Claim("ChapterId", "7"));
        var documentService = Substitute.For<IDocumentService>();
        documentService.GetChapterRejectionBehaviorAsync(7, "Manager")
            .Returns(DocumentRejectionBehavior.ReturnToFacilitator);
        documentService.GetShareApprovedReportCardsWithSponsorsAsync(7, "Manager").Returns(true);
        Services.AddSingleton(documentService);
        var emailSettingsService = Substitute.For<IChapterEmailSettingsService>();
        emailSettingsService.GetEditorAsync(7, Arg.Any<CancellationToken>()).Returns(new ChapterEmailSettingsEditor
        {
            SenderEmailAddress = "notifications@chapter.example",
        });
        Services.AddSingleton(emailSettingsService);
        Services.AddSingleton(new Fonbec.Web.Ui.Components.Layout.NavMenuRefresh());
        Render<MudPopoverProvider>();

        var page = Render<ChapterSettings>();

        page.Markup.Should().Contain("notifications@chapter.example");
        page.FindComponents<MudTextField<string>>()
            .Should().NotContain(field => field.Instance.Value == "notifications@chapter.example");
    }
}