using Azure;
using Azure.Communication.Email;
using Fonbec.Web.Logic.Builders;
using Fonbec.Web.Logic.Models;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Fonbec.Web.Logic.Email;

namespace Fonbec.Web.Logic.Util;

public interface IEmailMessageSender
{
    Task SendEmailAsync(string email, string subject, string htmlMessage, int? chapterId = null);

    Task SendEmailAsync(Recipient recipient, string subject, string htmlMessage, int? chapterId = null);

    Task SendEmailAsync(
        IReadOnlyList<Recipient> to,
        IReadOnlyList<Recipient> cc,
        IReadOnlyList<Recipient> bcc,
        string subject,
        string htmlMessage,
        int? chapterId = null);
}

public class EmailMessageSender(
    IConfiguration configuration,
    ILogger<EmailMessageSender> logger,
    EmailClient emailClient,
    IChapterSenderAddressProvider senderAddresses,
    ProvisionedEmailDomains domains)
    : IEmailMessageSender
{
    public Task SendEmailAsync(string email, string subject, string htmlMessage, int? chapterId = null) =>
        SendEmailAsync([new Recipient(email)], [], [], subject, htmlMessage, chapterId);

    public Task SendEmailAsync(Recipient recipient, string subject, string htmlMessage, int? chapterId = null) =>
        SendEmailAsync([recipient], [], [], subject, htmlMessage, chapterId);

    public async Task SendEmailAsync(
        IReadOnlyList<Recipient> to,
        IReadOnlyList<Recipient> cc,
        IReadOnlyList<Recipient> bcc,
        string subject,
        string htmlMessage,
        int? chapterId = null)
    {
        string senderAddress;
        try
        {
            senderAddress = chapterId is { } id
                ? senderAddresses.GetSenderAddress(id)
                : domains.IdentitySenderAddress
                  ?? throw new InvalidOperationException("Email:IdentitySenderAddress is required for emails without a chapter.");
        }
        catch (InvalidOperationException ex)
        {
            logger.LogError(ex, "Sender resolution failed for chapter {ChapterId}; email was not sent", chapterId);
            throw;
        }

        var emailMessageBuilder = new EmailMessageBuilder(configuration, [.. to], subject, htmlMessage, senderAddress);
        emailMessageBuilder.Cc.AddRange(cc);
        emailMessageBuilder.Bcc.AddRange(bcc);

        var emailMessage = emailMessageBuilder.Build();

        try
        {
            // Started returns once Azure has accepted the message. Waiting until Completed
            // polls until delivery processing finishes and blocks the caller for seconds.
            var emailSendOperation = await emailClient.SendAsync(
                WaitUntil.Started,
                emailMessage);

            logger.LogDebug("Email accepted for delivery. OperationId = {OperationId}", emailSendOperation?.Id);
        }
        catch (RequestFailedException ex)
        {
            // OperationID is contained in the exception message and can be used for troubleshooting purposes
            logger.LogError("Email send operation failed with error code: {ErrorCode}, message: {Message}", ex.ErrorCode, ex.Message);
            throw;
        }
    }
}