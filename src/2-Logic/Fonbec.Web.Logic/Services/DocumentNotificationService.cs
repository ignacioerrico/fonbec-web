using Fonbec.Web.DataAccess.DataModels.Documents;
using Fonbec.Web.DataAccess.Entities.Enums;
using Fonbec.Web.DataAccess.Repositories;
using Fonbec.Web.Logic.Email;
using Fonbec.Web.Logic.Models;
using Fonbec.Web.Logic.Util;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Fonbec.Web.Logic.Services;

public interface IDocumentNotificationService
{
    Task NotifySponsorsAsync(long documentId, CancellationToken cancellationToken = default);

    Task NotifyChapterManagersPlanReadyAsync(
        int chapterId,
        int planId,
        DateTime planStartsOn,
        CancellationToken cancellationToken = default);

    Task NotifyFacilitatorOfDocumentRejectionAsync(long documentId, CancellationToken cancellationToken = default);

    Task NotifyManagersOfHeldRejectionAsync(long documentId, CancellationToken cancellationToken = default);
}

public class DocumentNotificationService(
    IDocumentRepository documentRepository,
    IUserRepository userRepository,
    IEmailMessageSender emailMessageSender,
    IConfiguration configuration,
    ILogger<DocumentNotificationService> logger,
    IEmailComposer? emailComposer = null) : IDocumentNotificationService
{
    private readonly IEmailComposer _emailComposer = emailComposer ?? EmailComposer.Defaults;
    private const int MaxSendAttempts = 3;
    private const int MaxConcurrentSends = 4;

    public async Task NotifySponsorsAsync(long documentId, CancellationToken cancellationToken = default)
    {
        var shares = await documentRepository.GetUnnotifiedSharesAsync(documentId);
        var baseUrl = configuration["App:BaseUrl"]?.TrimEnd('/')
                      ?? throw new InvalidOperationException("App:BaseUrl is not configured.");

        await ForEachWithConcurrencyAsync(
            shares,
            share => NotifyShareAsync(documentId, share, baseUrl, cancellationToken),
            cancellationToken);
    }

    public async Task NotifyChapterManagersPlanReadyAsync(
        int chapterId,
        int planId,
        DateTime planStartsOn,
        CancellationToken cancellationToken = default)
    {
        var managers = await userRepository.GetChapterManagerContactsAsync(chapterId);
        if (managers.Count == 0)
        {
            return;
        }

        var baseUrl = configuration["App:BaseUrl"]?.TrimEnd('/')
                      ?? throw new InvalidOperationException("App:BaseUrl is not configured.");

        var progressUrl = $"{baseUrl}/planificaciones/{planId}/cartas";
        var message = await _emailComposer.ComposeAsync(
            chapterId,
            EmailMessageKind.PlanReady,
            EmailNotificationValues.ForPlan(planStartsOn, progressUrl),
            cancellationToken);

        await ForEachWithConcurrencyAsync(
            managers,
            manager => SendWithRetryAsync(
                new Recipient(manager.Email, manager.FullName),
                message.Subject,
                message.HtmlBody,
                planId,
                chapterId,
                cancellationToken),
            cancellationToken);
    }

    public async Task NotifyFacilitatorOfDocumentRejectionAsync(
        long documentId, CancellationToken cancellationToken = default)
    {
        try
        {
            await NotifyFacilitatorOfDocumentRejectionCoreAsync(documentId, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(
                ex,
                "Facilitator rejection notification for document {DocumentId} failed",
                documentId);
        }
    }

    private async Task NotifyFacilitatorOfDocumentRejectionCoreAsync(
        long documentId, CancellationToken cancellationToken)
    {
        var notice = await documentRepository.GetFacilitatorRejectionNotificationAsync(documentId);
        if (notice is null)
        {
            logger.LogWarning(
                "Document {DocumentId} was not found for the facilitator rejection notification",
                documentId);
            return;
        }

        if (notice.Status != DocumentStatus.Rejected || notice.FacilitatorRejectionNotifiedOn is not null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(notice.FacilitatorEmail))
        {
            logger.LogWarning(
                "Document {DocumentId} was rejected but the facilitator has no email, so no notification was sent",
                documentId);
            await documentRepository.MarkFacilitatorRejectionNotifiedAsync(documentId, DateTime.UtcNow);
            return;
        }

        var baseUrl = configuration["App:BaseUrl"]?.Trim().TrimEnd('/');
        if (string.IsNullOrEmpty(baseUrl))
        {
            logger.LogError(
                "App:BaseUrl is not configured; facilitator rejection notification for document {DocumentId} was not sent",
                documentId);
            return;
        }

        var message = await _emailComposer.ComposeAsync(
            notice.ChapterId,
            EmailMessageKind.DocumentRejected,
            EmailNotificationValues.ForFacilitatorRejection(
                notice, $"{baseUrl}/mediadores/mis-becarios"),
            cancellationToken);

        for (var attempt = 1; attempt <= MaxSendAttempts; attempt++)
        {
            try
            {
                await emailMessageSender.SendEmailAsync(
                    new Recipient(notice.FacilitatorEmail.Trim(), notice.FacilitatorFullName),
                    message.Subject,
                    message.HtmlBody,
                    notice.ChapterId);
                await documentRepository.MarkFacilitatorRejectionNotifiedAsync(documentId, DateTime.UtcNow);
                return;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (attempt < MaxSendAttempts)
            {
                logger.LogWarning(
                    ex,
                    "Facilitator rejection notification for document {DocumentId} attempt {Attempt}/{MaxAttempts} failed",
                    documentId,
                    attempt,
                    MaxSendAttempts);
                await Task.Delay(TimeSpan.FromMilliseconds(500 * attempt), cancellationToken);
            }
            catch (Exception ex)
            {
                logger.LogError(
                    ex,
                    "Facilitator rejection notification for document {DocumentId} failed after {MaxAttempts} attempts; leaving unmarked for retry",
                    documentId,
                    MaxSendAttempts);
            }
        }
    }

    public async Task NotifyManagersOfHeldRejectionAsync(
        long documentId, CancellationToken cancellationToken = default)
    {
        try
        {
            await NotifyManagersOfHeldRejectionCoreAsync(documentId, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogError(
                ex,
                "Manager notification for held rejection {DocumentId} failed",
                documentId);
        }
    }

    private async Task NotifyManagersOfHeldRejectionCoreAsync(
        long documentId, CancellationToken cancellationToken)
    {
        var notice = await documentRepository.GetHeldRejectionManagerNotificationAsync(documentId);
        if (notice is null)
        {
            logger.LogWarning(
                "Document {DocumentId} was not found for the held-rejection manager notification",
                documentId);
            return;
        }

        if (notice.Status != DocumentStatus.PendingManagerDecision
            || notice.ManagersNotifiedOfHeldRejectionOn is not null)
        {
            return;
        }

        var baseUrl = configuration["App:BaseUrl"]?.Trim().TrimEnd('/');
        if (string.IsNullOrEmpty(baseUrl))
        {
            logger.LogError(
                "App:BaseUrl is not configured; manager notification for held rejection {DocumentId} was not sent",
                documentId);
            return;
        }

        var managers = await userRepository.GetChapterManagerContactsAsync(notice.ChapterId) ?? [];
        if (managers.Count == 0)
        {
            logger.LogWarning(
                "Document {DocumentId} is waiting for a manager decision but the chapter has no manager email, so no notification was sent",
                documentId);
            await documentRepository.MarkManagersNotifiedOfHeldRejectionAsync(documentId, DateTime.UtcNow);
            return;
        }

        var rejectedDocumentsUrl = $"{baseUrl}/rechazados";
        var allSent = true;

        foreach (var manager in managers)
        {
            var nickName = EmailNotificationValues.NickOrFirst(
                manager.NickName,
                string.IsNullOrWhiteSpace(manager.FirstName)
                    ? EmailNotificationValues.FirstWord(manager.FullName)
                    : manager.FirstName);
            var message = await _emailComposer.ComposeAsync(
                notice.ChapterId,
                EmailMessageKind.HeldRejection,
                EmailNotificationValues.ForHeldRejection(notice, nickName, rejectedDocumentsUrl),
                cancellationToken);
            if (!await SendManagerHeldRejectionAsync(
                    new Recipient(manager.Email.Trim(), manager.FullName),
                    message,
                    documentId,
                    notice.ChapterId,
                    cancellationToken))
            {
                allSent = false;
            }
        }

        if (allSent)
        {
            await documentRepository.MarkManagersNotifiedOfHeldRejectionAsync(documentId, DateTime.UtcNow);
        }
    }

    private async Task<bool> SendManagerHeldRejectionAsync(
        Recipient recipient,
        ComposedEmail message,
        long documentId,
        int chapterId,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= MaxSendAttempts; attempt++)
        {
            try
            {
                await emailMessageSender.SendEmailAsync(
                    recipient,
                    message.Subject,
                    message.HtmlBody,
                    chapterId);
                return true;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (attempt < MaxSendAttempts)
            {
                logger.LogWarning(
                    ex,
                    "Manager notification for held rejection {DocumentId} to {Email} attempt {Attempt}/{MaxAttempts} failed",
                    documentId,
                    recipient.EmailAddress,
                    attempt,
                    MaxSendAttempts);
                await Task.Delay(TimeSpan.FromMilliseconds(500 * attempt), cancellationToken);
            }
            catch (Exception ex)
            {
                logger.LogError(
                    ex,
                    "Manager notification for held rejection {DocumentId} to {Email} failed after {MaxAttempts} attempts; leaving unmarked for retry",
                    documentId,
                    recipient.EmailAddress,
                    MaxSendAttempts);
            }
        }

        return false;
    }

    private static async Task ForEachWithConcurrencyAsync<T>(
        IEnumerable<T> items,
        Func<T, Task> action,
        CancellationToken cancellationToken)
    {
        using var gate = new SemaphoreSlim(MaxConcurrentSends);
        var tasks = items.Select(async item =>
        {
            await gate.WaitAsync(cancellationToken);
            try
            {
                await action(item);
            }
            finally
            {
                gate.Release();
            }
        });

        await Task.WhenAll(tasks);
    }

    private async Task NotifyShareAsync(
        long documentId,
        DocumentShareNotificationDataModel share,
        string baseUrl,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= MaxSendAttempts; attempt++)
        {
            try
            {
                // A share with no primary address is not emailed. CC/BCC are copies of that mail,
                // not a substitute To, and the share is still marked notified so it is not retried.
                // The document remains available on the recipient's history page.
                if (!string.IsNullOrWhiteSpace(share.RecipientEmail))
                {
                    var segment = share.IsCompany ? "empresas" : "padrinos";
                    var historyUrl = $"{baseUrl}/{segment}/{share.PublicAccessToken}/{share.StudentId}";
                    var message = await _emailComposer.ComposeAsync(
                        share.ChapterId,
                        EmailMessageKind.NewDocument,
                        EmailNotificationValues.ForDocument(share, historyUrl),
                        cancellationToken);
                    var (to, cc, bcc) = BuildRecipients(share);

                    await emailMessageSender.SendEmailAsync(to, cc, bcc, message.Subject, message.HtmlBody, share.ChapterId);
                }

                await documentRepository.MarkShareNotifiedAsync(share.DocumentShareId, DateTime.UtcNow);
                return;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (attempt < MaxSendAttempts)
            {
                logger.LogWarning(
                    ex,
                    "Document {DocumentId} share {DocumentShareId} notification attempt {Attempt}/{MaxAttempts} failed",
                    documentId,
                    share.DocumentShareId,
                    attempt,
                    MaxSendAttempts);

                await Task.Delay(TimeSpan.FromMilliseconds(500 * attempt), cancellationToken);
            }
            catch (Exception ex)
            {
                logger.LogError(
                    ex,
                    "Document {DocumentId} share {DocumentShareId} notification failed after {MaxAttempts} attempts; leaving unmarked for retry",
                    documentId,
                    share.DocumentShareId,
                    MaxSendAttempts);
            }
        }
    }

    private async Task SendWithRetryAsync(
        Recipient recipient,
        string subject,
        string html,
        int planId,
        int chapterId,
        CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= MaxSendAttempts; attempt++)
        {
            try
            {
                await emailMessageSender.SendEmailAsync(recipient, subject, html, chapterId);
                return;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (attempt < MaxSendAttempts)
            {
                logger.LogWarning(
                    ex,
                    "Plan-ready notification to {Email} for plan {PlanId} attempt {Attempt}/{MaxAttempts} failed",
                    recipient.EmailAddress,
                    planId,
                    attempt,
                    MaxSendAttempts);

                await Task.Delay(TimeSpan.FromMilliseconds(500 * attempt), cancellationToken);
            }
            catch (Exception ex)
            {
                logger.LogError(
                    ex,
                    "Plan-ready notification to {Email} for plan {PlanId} failed after {MaxAttempts} attempts",
                    recipient.EmailAddress,
                    planId,
                    MaxSendAttempts);
            }
        }
    }

    private (IReadOnlyList<Recipient> To, IReadOnlyList<Recipient> Cc, IReadOnlyList<Recipient> Bcc) BuildRecipients(
        DocumentShareNotificationDataModel share)
    {
        IReadOnlyList<Recipient> to =
        [
            string.IsNullOrWhiteSpace(share.RecipientFullName)
                ? new Recipient(share.RecipientEmail)
                : new Recipient(share.RecipientEmail, share.RecipientFullName)
        ];
        if (share.IsCompany || share.AdditionalRecipients.Count == 0)
        {
            return (to, [], []);
        }

        var primaryEmail = NormalizeEmail(share.RecipientEmail);
        var chosen = new Dictionary<string, AdditionalRecipientChoice>(StringComparer.Ordinal);

        foreach (var extra in share.AdditionalRecipients)
        {
            var email = extra.RecipientEmail?.Trim() ?? string.Empty;
            if (email.Length == 0 || !ContactFieldValidator.IsValidEmail(email))
            {
                LogSkippedAdditionalRecipient(share.DocumentShareId, extra.RecipientEmail, extra.SendAsBcc);
                continue;
            }

            var normalized = NormalizeEmail(email);
            if (normalized.Length == 0 || normalized == primaryEmail)
            {
                continue;
            }

            if (chosen.TryGetValue(normalized, out var existing))
            {
                if (extra.SendAsBcc && !existing.SendAsBcc)
                {
                    chosen[normalized] = existing with { SendAsBcc = true };
                }

                continue;
            }

            var displayName = string.IsNullOrWhiteSpace(extra.RecipientName) ? null : extra.RecipientName.Trim();
            chosen[normalized] = new AdditionalRecipientChoice(email, displayName, extra.SendAsBcc);
        }

        var cc = new List<Recipient>();
        var bcc = new List<Recipient>();
        foreach (var extra in chosen.Values)
        {
            var recipient = extra.DisplayName is null
                ? new Recipient(extra.Email)
                : new Recipient(extra.Email, extra.DisplayName);

            if (extra.SendAsBcc)
            {
                bcc.Add(recipient);
            }
            else
            {
                cc.Add(recipient);
            }
        }

        return (to, cc, bcc);
    }

    private void LogSkippedAdditionalRecipient(long documentShareId, string? email, bool sendAsBcc)
    {
        // BCC addresses stay off Information and above. CC skips are operational and include the address.
        if (sendAsBcc)
        {
            logger.LogWarning(
                "Skipping invalid BCC recipient for document share {DocumentShareId}",
                documentShareId);
            logger.LogDebug(
                "Skipped BCC address {Email} for document share {DocumentShareId}",
                email,
                documentShareId);
            return;
        }

        logger.LogWarning(
            "Skipping invalid CC recipient {Email} for document share {DocumentShareId}",
            email,
            documentShareId);
    }

    private static string NormalizeEmail(string? email) =>
        string.IsNullOrWhiteSpace(email) ? string.Empty : email.Trim().ToLower();

    private readonly record struct AdditionalRecipientChoice(string Email, string? DisplayName, bool SendAsBcc);
}