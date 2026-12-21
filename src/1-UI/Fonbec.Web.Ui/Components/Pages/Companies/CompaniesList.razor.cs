using Fonbec.Web.DataAccess.Constants;
using Fonbec.Web.Logic.ExtensionMethods;
using Fonbec.Web.Logic.Models.Companies;
using Fonbec.Web.Logic.Models.Companies.Input;
using Fonbec.Web.Logic.Services;
using Fonbec.Web.Logic.Util;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace Fonbec.Web.Ui.Components.Pages.Companies;

[PageMetadata(nameof(CompaniesList), "Lista de empresas", [FonbecRole.Manager])]
public partial class CompaniesList : AuthenticationRequiredComponentBase
{
    private List<CompaniesListViewModel> _viewModels = [];

    private CompaniesListViewModel _originalViewModel = new();

    private string _searchString = string.Empty;

    private RelatedCount _sponsorCountFilter = RelatedCount.Any;

    [Inject]
    public ICompanyService CompanyService { get; set; } = null!;

    protected override async Task OnInitializedAsync()
    {
        await base.OnInitializedAsync();

        Loading = true;

        _viewModels = await CompanyService.GetAllCompaniesAsync();

        Loading = false;
    }
    private bool Filter(CompaniesListViewModel viewModel) =>
        _sponsorCountFilter.Matches(viewModel.CompanySponsors.Count)
        && (string.IsNullOrWhiteSpace(_searchString)
            || viewModel.CompanyName.ContainsIgnoringAccents(_searchString)
            || (!string.IsNullOrEmpty(viewModel.CompanyEmail)
                && viewModel.CompanyEmail.Contains(_searchString, StringComparison.OrdinalIgnoreCase))
            || (!string.IsNullOrEmpty(viewModel.CompanyPhoneNumber)
                && viewModel.CompanyPhoneNumber.ContainsIgnoringSpaces(_searchString))
            || viewModel.SponsoredStudents.Any(student => student.Name.ContainsIgnoringAccents(_searchString))
            || viewModel.CompanySponsors.Any(sponsor => sponsor.ContainsIgnoringAccents(_searchString))
            || viewModel.CompanyPointsOfContact.Any(contact => contact.ContainsIgnoringAccents(_searchString)));

    private void StartedEditingItem(CompaniesListViewModel originalViewModel) =>
        _originalViewModel = originalViewModel.DeepClone();

    private async Task<DataGridEditFormAction> CommittedItemChangesAsync(CompaniesListViewModel modifiedViewModel)
    {
        if (_originalViewModel.IsEqualTo(modifiedViewModel))
        {
            Snackbar.Add("No se realizaron cambios.", Severity.Info);
            return DataGridEditFormAction.Close;
        }

        if (modifiedViewModel.CompanyName != _originalViewModel.CompanyName
            && await CompanyService.CompanyNameExistsAsync(modifiedViewModel.CompanyName, modifiedViewModel.CompanyId))
        {
            Snackbar.Add("Ya existe una empresa con ese nombre.", Severity.Error);
            RevertItemChanges(modifiedViewModel.CompanyId);
            return DataGridEditFormAction.Close;
        }

        var updateCompanyInputModel = new UpdateCompanyInputModel(
            modifiedViewModel.CompanyId,
            modifiedViewModel.CompanyName,
            modifiedViewModel.CompanyPhoneNumber,
            modifiedViewModel.CompanyEmail,
            modifiedViewModel.CompanyNotes,
            FonbecClaim.UserId
        );

        Loading = true;

        var result = await CompanyService.UpdateCompanyAsync(updateCompanyInputModel);

        Loading = false;

        if (!result.AnyAffectedRows)
        {
            Snackbar.Add("No se pudo actualizar la empresa.", Severity.Error);
            RevertItemChanges(modifiedViewModel.CompanyId);
            return DataGridEditFormAction.Close;
        }

        var updated = _viewModels.Single(vm => vm.CompanyId == modifiedViewModel.CompanyId);
        updated.LastUpdatedOnUtc = DateTime.Now;
        updated.Notes = modifiedViewModel.CompanyNotes;

        return DataGridEditFormAction.Close;
    }

    private void RevertItemChanges(int companyId)
    {
        var index = _viewModels.FindIndex(vm => vm.CompanyId == companyId);
        if (index >= 0)
        {
            _viewModels[index] = _originalViewModel.DeepClone();
        }
    }
}