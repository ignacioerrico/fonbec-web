using System.ComponentModel.DataAnnotations;
using Fonbec.Web.Logic.Email;
using Fonbec.Web.Ui.Localization;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Localization;

namespace Fonbec.Web.Ui.Components.NonPages.Selectors;

public partial class ProvisionedDomainSelector
{
    private string SelectedDomain => string.IsNullOrWhiteSpace(Domain) ? Domains.Domains[0] : Domain;

    [Parameter]
    public string LocalPart { get; set; } = string.Empty;

    [Parameter]
    public EventCallback<string> LocalPartChanged { get; set; }

    [Parameter]
    public string Domain { get; set; } = string.Empty;

    [Parameter]
    public EventCallback<string> DomainChanged { get; set; }

    [Inject]
    public ProvisionedEmailDomains Domains { get; set; } = default!;

    [Inject]
    public IStringLocalizer<SharedResources> L { get; set; } = default!;

    protected override async Task OnInitializedAsync()
    {
        if (string.IsNullOrWhiteSpace(Domain))
        {
            await DomainChanged.InvokeAsync(Domains.Domains[0]);
        }
    }

    private string? ValidateLocalPart(string value)
    {
        try
        {
            Domains.BuildAddress(value, Domains.Domains[0]);
            return null;
        }
        catch (ValidationException)
        {
            return L["SenderEmailAddressInvalid"].Value;
        }
    }

    private string? ValidateDomain(string value) =>
        Domains.Domains.Contains(value, StringComparer.OrdinalIgnoreCase)
            ? null
            : L["SenderEmailAddressInvalid"].Value;
}