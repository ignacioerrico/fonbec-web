using Fonbec.Web.DataAccess;
using Fonbec.Web.DataAccess.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Fonbec.Web.Logic.Email;

public sealed class ChapterSenderAddressInitializer(
    IDbContextFactory<FonbecWebDbContext> factory,
    ProvisionedEmailDomains domains,
    IChapterSenderAddressProvider provider,
    ILogger<ChapterSenderAddressInitializer> logger)
{
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);

        // Read a nullable DTO while the staged migration's column can still contain NULL.
        // The final required EF property cannot safely materialize those legacy values.
        var chapters = await db.Database
            .SqlQuery<SenderAddressRow>($"SELECT Id, SenderEmailAddress FROM Chapters")
            .ToListAsync(cancellationToken);
        var addresses = new Dictionary<int, string>();
        foreach (var chapter in chapters)
        {
            var address = chapter.SenderEmailAddress;
            if (string.IsNullOrWhiteSpace(address))
            {
                address = domains.DefaultSenderAddress
                    ?? throw new InvalidOperationException(
                        "Email:DefaultSenderAddress is required to migrate existing chapters without sender addresses.");
            }

            try
            {
                domains.ValidateAddress(address);
            }
            catch (System.ComponentModel.DataAnnotations.ValidationException ex)
            {
                logger.LogError(ex, "Invalid sender address or unprovisioned domain for chapter {ChapterId}", chapter.Id);
                throw new InvalidOperationException(
                    $"Chapter {chapter.Id} has an invalid sender address or a domain absent from Email:ProvisionedDomains.", ex);
            }

            addresses.Add(chapter.Id, address);
        }

        var missingIds = chapters.Where(chapter => string.IsNullOrWhiteSpace(chapter.SenderEmailAddress))
            .Select(chapter => chapter.Id)
            .ToList();
        if (missingIds.Count > 0)
        {
            await db.Set<Chapter>()
                .Where(chapter => missingIds.Contains(chapter.Id))
                .ExecuteUpdateAsync(
                    setters => setters.SetProperty(chapter => chapter.SenderEmailAddress, domains.DefaultSenderAddress!),
                    cancellationToken);
        }

        foreach (var (chapterId, address) in addresses)
        {
            provider.SetSenderAddress(chapterId, address);
        }
    }

    private sealed class SenderAddressRow
    {
        public int Id { get; set; }
        public string? SenderEmailAddress { get; set; }
    }
}