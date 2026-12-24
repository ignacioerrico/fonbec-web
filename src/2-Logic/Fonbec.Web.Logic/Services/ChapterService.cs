using Fonbec.Web.DataAccess.Constants;
using Fonbec.Web.DataAccess.DataModels.Chapters;
using Fonbec.Web.DataAccess.DataModels.Chapters.Input;
using Fonbec.Web.DataAccess.Repositories;
using Fonbec.Web.Logic.Constants;
using Fonbec.Web.Logic.Models;
using Fonbec.Web.Logic.Models.Chapters;
using Fonbec.Web.Logic.Models.Chapters.Input;
using Fonbec.Web.Logic.Models.Results;
using Mapster;
using Fonbec.Web.Logic.Email;
using Microsoft.Extensions.Logging;
using System.ComponentModel.DataAnnotations;

namespace Fonbec.Web.Logic.Services;

public interface IChapterService
{
    Task<string?> GetChapterNameAsync(int chapterId);
    Task<List<ChaptersListViewModel>> GetAllChaptersAsync();
    Task<List<ChaptersListViewModel>> GetChaptersForAdminListAsync();
    Task<List<SelectableModel<int>>> GetAllChaptersForSelectionAsync();
    Task<CrudResult> CreateChapterAsync(CreateChapterInputModel inputModel);
    Task<CrudResult> UpdateChapterAsync(UpdateChapterInputModel inputModel);
    Task<CrudResult> DeleteChapterAsync(int chapterId);
}

public class ChapterService(
    IChapterRepository chapterRepository,
    IUserRepository userRepository,
    ProvisionedEmailDomains domains,
    IChapterSenderAddressProvider senderAddresses,
    ILogger<ChapterService> logger) : IChapterService
{
    private static readonly SemaphoreSlim SenderUpdateLock = new(1, 1);

    public async Task<string?> GetChapterNameAsync(int chapterId)
    {
        return await chapterRepository.GetChapterNameAsync(chapterId);
    }

    public async Task<List<ChaptersListViewModel>> GetAllChaptersAsync()
    {
        var allChaptersDataModel = await chapterRepository.GetAllChaptersAsync();
        var chaptersListViewModel = allChaptersDataModel.Adapt<List<ChaptersListViewModel>>();
        return chaptersListViewModel;
    }

    public async Task<List<ChaptersListViewModel>> GetChaptersForAdminListAsync()
    {
        var chapters = await GetAllChaptersAsync();
        var directory = await chapterRepository.GetChapterDirectoryAsync();
        var grants = await userRepository.GetUserClaimsOfTypeAsync(FonbecGrants.ClaimType);
        var staffByChapter = directory.Staff
            .GroupBy(member => member.ChapterId)
            .ToDictionary(group => group.Key, group => group.ToList());

        foreach (var chapter in chapters)
        {
            var staff = staffByChapter.GetValueOrDefault(chapter.ChapterId) ?? [];
            chapter.Managers = People(staff, FonbecRole.Manager, grants);
            chapter.Facilitators = People(staff, FonbecRole.Uploader, grants);
            chapter.Reviewers = People(staff, FonbecRole.Reviewer, grants);
            chapter.StudentCount = directory.StudentCounts.GetValueOrDefault(chapter.ChapterId);
            chapter.SponsorCount = directory.SponsorCounts.GetValueOrDefault(chapter.ChapterId);
        }

        return chapters;
    }

    public async Task<List<SelectableModel<int>>> GetAllChaptersForSelectionAsync()
    {
        var chapters = await GetAllChaptersAsync();
        return chapters.Adapt<List<SelectableModel<int>>>();
    }

    public async Task<CrudResult> CreateChapterAsync(CreateChapterInputModel inputModel)
    {
        string address;
        try
        {
            address = domains.BuildAddress(inputModel.SenderEmailLocalPart, inputModel.SenderEmailDomain);
        }
        catch (ValidationException ex)
        {
            return new CrudResult(Errors: [ex.Message]);
        }

        var inputDataModel = inputModel.Adapt<CreateChapterInputDataModel>();
        inputDataModel.SenderEmailAddress = address;
        return await SaveAndSynchronizeAsync(
            () => chapterRepository.CreateChapterAsync(inputDataModel),
            () => inputDataModel.ChapterId,
            address);
    }

    public async Task<CrudResult> UpdateChapterAsync(UpdateChapterInputModel inputModel)
    {
        string address;
        try
        {
            address = domains.BuildAddress(inputModel.SenderEmailLocalPart, inputModel.SenderEmailDomain);
        }
        catch (ValidationException ex)
        {
            return new CrudResult(Errors: [ex.Message]);
        }

        var updateChapterInputDataModel = inputModel.Adapt<UpdateChapterInputDataModel>();
        updateChapterInputDataModel.SenderEmailAddress = address;
        return await SaveAndSynchronizeAsync(
            () => chapterRepository.UpdateChapterAsync(updateChapterInputDataModel),
            () => inputModel.ChapterId,
            address);
    }

    public Task<CrudResult> DeleteChapterAsync(int chapterId) =>
        SaveAndSynchronizeAsync(() => chapterRepository.DeleteChapterAsync(chapterId), () => chapterId, null);

    /// <summary>
    /// Centralize the common workflow for creating, updating, and deleting chapters.
    /// IMPORTANT: This is needed because sender addresses are stored in an in-memory singleton cache in ChapterSenderAddressProvider.cs,
    /// while chapter data is stored in the database. Email sending depends on that cache, so it must remain consistent with database changes.
    /// </summary>
    /// <param name="save">A function that performs the save operation and returns the number of affected rows.</param>
    /// <param name="chapterId">A function that returns the ID of the chapter being saved.</param>
    /// <param name="address">The sender email address associated with the chapter, or null if it should be removed from the cache.</param>
    /// <remarks>
    /// The <paramref name="address"/> parameter represents the sender email address associated with the chapter.
    /// If it is null, the chapter will be removed from the sender address cache.
    /// </remarks>
    /// <returns>A <see cref="CrudResult"/> indicating the outcome of the save and synchronization operation.</returns>
    private async Task<CrudResult> SaveAndSynchronizeAsync(Func<Task<int>> save, Func<int> chapterId, string? address)
    {
        // Serialize writes across scoped services so a later commit cannot leave an older cached address.
        // SenderUpdateLock is static, so all scoped ChapterService instances in the process serialize these operations.
        await SenderUpdateLock.WaitAsync();

        // At this point, the lock has been acquired. Any changes to the sender address cache must be synchronized with the database save operation.
        
        // The lock prevents this race:
        // - Request A saves address a@example.com.
        // - Request B saves address b@example.com.
        // - B updates the cache first.
        // - A updates it afterward.
        // - The database contains B's value, but the cache incorrectly contains A's value.

        // By serializing the database save and cache update together, the cache cannot end up reflecting an older operation after a newer one.
        // The helper also avoids duplicating this logic across CreateChapterAsync, UpdateChapterAsync, and DeleteChapterAsync in ChapterService.cs.

        try
        {
            // Save the chapter to the database.
            var affectedRows = await save();
            if (affectedRows > 0)
            {
                var id = chapterId();
                try
                {
                    if (address is null)
                    {
                        senderAddresses.RemoveChapter(id);
                    }
                    else
                    {
                        senderAddresses.SetSenderAddress(id, address);
                    }
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Sender cache synchronization failed after saving chapter {ChapterId}; reloading from database", id);
                    
                    // Recover if cache synchronization fails.
                    // Reload sender addresses from the database, and restore or remove the affected entry accordingly.
                    var persisted = await chapterRepository.GetSenderAddressesAsync();
                    if (persisted.TryGetValue(id, out var persistedAddress))
                    {
                        senderAddresses.SetSenderAddress(id, persistedAddress);
                    }
                    else
                    {
                        senderAddresses.RemoveChapter(id);
                    }
                }
            }

            return new CrudResult(affectedRows);
        }
        finally
        {
            // Release the lock to allow other operations to proceed.
            SenderUpdateLock.Release();
        }
    }

    private static List<ChapterStaffMemberViewModel> People(
        IEnumerable<ChapterStaffMemberDataModel> staff,
        string role,
        IReadOnlyDictionary<int, string> grants) =>
        staff
            .Where(member => member.Role == role)
            .OrderBy(member => member.LastName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(member => member.FirstName, StringComparer.OrdinalIgnoreCase)
            .Select(member => new ChapterStaffMemberViewModel
            {
                UserId = member.UserId,
                FirstName = member.FirstName,
                LastName = member.LastName,
                NickName = string.IsNullOrWhiteSpace(member.NickName) ? null : member.NickName,
                Email = member.Email,
                PhoneNumber = string.IsNullOrWhiteSpace(member.PhoneNumber) ? null : member.PhoneNumber,
                IsActive = member.IsActive,
                CanBeLockedOut = member.CanBeLockedOut,
                HasLinkedStudents = member.HasLinkedStudents,
                CanImproveImages = CanImproveImages(role, grants.GetValueOrDefault(member.UserId)),
            })
            .ToList();

    private static bool CanImproveImages(string role, string? grants) =>
        role is FonbecRole.Manager or FonbecRole.Reviewer
        && !string.IsNullOrWhiteSpace(grants)
        && grants.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Contains(DocumentPermission.DigitalImprovement, StringComparer.Ordinal);
}