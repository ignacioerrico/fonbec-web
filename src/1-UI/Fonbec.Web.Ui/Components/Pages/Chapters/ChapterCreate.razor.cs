using System.ComponentModel.DataAnnotations;
using System.Text.Encodings.Web;
using Fonbec.Web.DataAccess.Constants;
using Fonbec.Web.Logic.Email;
using Fonbec.Web.Logic.Models.Chapters.Input;
using Fonbec.Web.Logic.Services;
using Fonbec.Web.Ui.Constants;
using Fonbec.Web.Ui.Models.Chapter;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using MudBlazor;

namespace Fonbec.Web.Ui.Components.Pages.Chapters;

[PageMetadata(nameof(ChapterCreate), "Crear y actualizar filial", [FonbecRole.Admin])]
public partial class ChapterCreate : AuthenticationRequiredComponentBase
{
    private readonly ChapterCreateBindModel _bindModel = new();

    private bool _formValidationSucceeded;

    private MudTextField<string> _mudTextFieldName = null!;

    private bool _saving;

    private bool SaveButtonDisabled => Loading
                                       || _saving
                                       || !_formValidationSucceeded;

    private string? SenderEmailForMailFromWarning
    {
        get
        {
            try
            {
                return Domains.BuildAddress(_bindModel.SenderEmailLocalPart, _bindModel.SenderEmailDomain);
            }
            catch (ValidationException)
            {
                return null;
            }
        }
    }

    private MarkupString GetSenderEmailMailFromWarning(string senderEmail) =>
        (MarkupString)L["SenderEmailMailFromWarning",
            HtmlEncoder.Default.Encode(senderEmail),
            HtmlEncoder.Default.Encode(_bindModel.SenderEmailDomain)].Value;

    [Inject]
    public IChapterService ChapterService { get; set; } = null!;

    [Inject]
    public ProvisionedEmailDomains Domains { get; set; } = null!;

    protected override async Task OnInitializedAsync()
    {
        _bindModel.SenderEmailDomain = Domains.Domains[0];
        await base.OnInitializedAsync();
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender)
        {
            await _mudTextFieldName.FocusAsync();
        }

        await base.OnAfterRenderAsync(firstRender);
    }

    private async Task OnKeyDownAsync(KeyboardEventArgs e)
    {
        if (e.Key == "Enter" && !SaveButtonDisabled)
        {
            await Save();
        }
    }

    private async Task Save()
    {
        _saving = true;

        var createChapterInputModel = new CreateChapterInputModel(
            _bindModel.ChapterName,
            _bindModel.ChapterNotes,
            FonbecClaim.UserId,
            _bindModel.SenderEmailLocalPart,
            _bindModel.SenderEmailDomain);

        var result = await ChapterService.CreateChapterAsync(createChapterInputModel);
        if (!result.AnyAffectedRows)
        {
            Snackbar.Add(L[result.Errors?.FirstOrDefault() ?? "StudentCouldNotBeCreated"], Severity.Error);
            _saving = false;
            return;
        }

        _saving = false;

        NavigationManager.NavigateTo(NavRoutes.Chapters);
    }
}