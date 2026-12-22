using Fonbec.Web.DataAccess.Constants;
using Fonbec.Web.DataAccess.Entities.Enums;
using Fonbec.Web.Logic.ExtensionMethods;
using Fonbec.Web.Logic.Models.Sponsorships;
using Fonbec.Web.Logic.Models.Students;
using Fonbec.Web.Logic.Models.Students.Input;
using Fonbec.Web.Logic.Services;
using Fonbec.Web.Logic.Util;
using Fonbec.Web.Ui.Components.NonPages.Dialogs;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace Fonbec.Web.Ui.Components.Pages.Students;

[PageMetadata(nameof(StudentsList), "Lista de becarios", [FonbecRole.Admin, FonbecRole.Manager])]
public partial class StudentsList : AuthenticationRequiredComponentBase
{
    private List<StudentsListViewModel> _viewModels = [];

    private StudentsListViewModel _originalViewModel = new();

    private IEnumerable<string> _allEducationLevels = [];

    private IEnumerable<string> _allReportCardAssessments = [];

    private IEnumerable<string> _allFacilitators = [];

    private IEnumerable<string> _allChapters = [];

    private string _searchString = string.Empty;

    private bool _fullView = true;

    private bool _sortByLastName;

    private RelatedCount _sponsorCountFilter = RelatedCount.Any;

    private bool ShowLetterAssessments => _viewModels.Any(vm => vm.HasLetterAssessment);

    [Inject]
    public IStudentService StudentService { get; set; } = null!;

    [Inject]
    public IDialogService DialogService { get; set; } = null!;

    protected override async Task OnInitializedAsync()
    {
        await base.OnInitializedAsync();

        Loading = true;

        _viewModels = await StudentService.GetAllStudentsAsync(FonbecClaim.ChapterId);

        _allEducationLevels = Enum.GetValues<EducationLevel>()
            .Select(el => el.EnumToString());

        _allReportCardAssessments = Enum.GetValues<ReportCardAssessment>()
            .Select(assessment => assessment.EnumToString())
            .Append(StudentsListViewModel.NoReportCardAssessmentLabel);

        _allFacilitators = _viewModels.Select(vm => vm.FacilitatorFullName)
            .Distinct()
            .OrderBy(fn => fn);

        _allChapters = _viewModels.Select(vm => vm.StudentChapterName)
            .Distinct()
            .OrderBy(cn => cn);

        Loading = false;
    }

    /// <summary>
    /// Called by MudTable to determine if a row should be displayed
    /// </summary>
    /// <param name="viewModel">The student view model to evaluate against the search string. Cannot be null.</param>
    /// <returns>true if the student matches the search string in any of the relevant fields; otherwise, false.</returns>
    private bool Filter(StudentsListViewModel viewModel) =>
        _sponsorCountFilter.Matches(ActiveOrUpcomingSponsorCount(viewModel))
        && (string.IsNullOrWhiteSpace(_searchString)
            || $"{viewModel.StudentFirstName} {viewModel.StudentLastName}".ContainsIgnoringAccents(_searchString)
            || (!string.IsNullOrEmpty(viewModel.StudentNickName)
                && $"{viewModel.StudentNickName} {viewModel.StudentLastName}".ContainsIgnoringAccents(_searchString))
            || viewModel.FacilitatorFullName.ContainsIgnoringAccents(_searchString)
            || viewModel.ActiveSponsors.Any(s => s.Name.ContainsIgnoringAccents(_searchString))
            || (!string.IsNullOrEmpty(viewModel.StudentEmail)
                && viewModel.StudentEmail.Contains(_searchString, StringComparison.OrdinalIgnoreCase))
            || (!string.IsNullOrEmpty(viewModel.StudentPhoneNumber)
                && viewModel.StudentPhoneNumber.ContainsIgnoringSpaces(_searchString)));

    private static int ActiveOrUpcomingSponsorCount(StudentsListViewModel viewModel) =>
        viewModel.ActiveSponsors.Count(sponsor => sponsor.TimelineStatus != SponsorshipTimelineStatus.Finished);

    private void StartedEditingItem(StudentsListViewModel originalViewModel) =>
        _originalViewModel = originalViewModel.DeepClone();

    private async Task<DataGridEditFormAction> CommittedItemChangesAsync(StudentsListViewModel modifiedViewModel)
    {
        if (_originalViewModel.IsEqualTo(modifiedViewModel))
        {
            Snackbar.Add("No se realizaron cambios.", Severity.Info);
            return DataGridEditFormAction.Close;
        }

        var updateStudentInputModel = new UpdateStudentInputModel(
            modifiedViewModel.StudentId,
            modifiedViewModel.StudentFirstName,
            modifiedViewModel.StudentLastName,
            modifiedViewModel.StudentNickName,
            modifiedViewModel.StudentEmail,
            modifiedViewModel.StudentPhoneNumber,
            modifiedViewModel.Notes,
            modifiedViewModel.StudentSecondarySchoolStartYear,
            modifiedViewModel.StudentUniversityStartYear,
            modifiedViewModel.FacilitatorId,
            FonbecClaim.UserId
        );

        Loading = true;

        try
        {
            var result = await StudentService.UpdateStudentAsync(updateStudentInputModel);
            if (result.AnyAffectedRows)
            {
                // Update timestamp in UI
                _viewModels.Single(vm => vm.StudentId == modifiedViewModel.StudentId).LastUpdatedOnUtc = DateTime.Now;
                Snackbar.Add(L["StudentSuccessfullyUpdated"], Severity.Success);
            }
            else
            {
                Snackbar.Add(L["StudentCouldNotBeUpdated"], Severity.Error);
                RevertItemChanges(modifiedViewModel.StudentId);
            }
        }
        catch (InvalidOperationException exception)
        {
            Snackbar.Add(exception.Message, Severity.Error);
            RevertItemChanges(modifiedViewModel.StudentId);
        }
        finally
        {
            Loading = false;
        }

        return DataGridEditFormAction.Close;
    }

    private void RevertItemChanges(int studentId)
    {
        var index = _viewModels.FindIndex(vm => vm.StudentId == studentId);
        if (index >= 0)
        {
            _viewModels[index] = _originalViewModel.DeepClone();
        }
    }

    private List<ChartSeries<double>> AssessmentSeries(LetterAssessmentSummaryViewModel assessment) =>
    [
        new() { Name = L["Spelling"], Data = assessment.SpellingByPlan },
        new() { Name = L["Legibility"], Data = assessment.PenmanshipByPlan },
        new() { Name = L["Contents"], Data = assessment.ContentByPlan },
    ];

    private static string ReportCardAssessmentTooltip(LatestReportCardAssessmentViewModel assessment)
    {
        var period = assessment.Period.ToDateTime(TimeOnly.MinValue).ToSpanishMonthYear();
        return string.IsNullOrWhiteSpace(assessment.Description)
            ? period
            : $"{period} — {assessment.Description}";
    }

    private string StudentFullName(StudentsListViewModel viewModel) =>
        _sortByLastName
            ? $"{viewModel.StudentLastName}, {viewModel.StudentFirstName}"
            : $"{viewModel.StudentFirstName} {viewModel.StudentLastName}";

    private async Task OpenUploadDialogAsync(StudentsListViewModel viewModel)
    {
        if (FonbecClaim.ChapterId is not { } managerChapterId)
        {
            Snackbar.Add(L["UnableToUploadDocumentForStudent"], Severity.Error);
            return;
        }

        var parameters = new DialogParameters<ManagerUploadTypePickerDialog>
        {
            { d => d.StudentId, viewModel.StudentId },
            { d => d.StudentFullName, StudentFullName(viewModel) },
            { d => d.ManagerChapterId, managerChapterId },
        };

        await DialogService.ShowAsync<ManagerUploadTypePickerDialog>(L["UploadDocument"], parameters);
    }
}