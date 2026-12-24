using Azure;
using Azure.Communication.Email;
using FluentAssertions;
using Fonbec.Web.Logic.Models;
using Fonbec.Web.Logic.Util;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Fonbec.Web.Logic.Email;

namespace Fonbec.Web.Logic.Tests.Util;

public class EmailMessageSenderTests
{
    [Fact]
    public async Task UsesChapterSenderForEveryMessage_NotIdentityConfiguration()
    {
        var (sender, sent) = CreateSender();
        await sender.SendEmailAsync("recipient@fonbec.test", "North", "<p>Same content</p>", 1);
        await sender.SendEmailAsync("recipient@fonbec.test", "South", "<p>Same content</p>", 2);

        sent.Select(message => message.SenderAddress).Should().Equal("north@fonbec.test", "south@fonbec.test");
    }

    [Fact]
    public async Task MissingChapterNeverFallsBackToIdentitySender()
    {
        var (sender, sent) = CreateSender();
        var send = () => sender.SendEmailAsync("recipient@fonbec.test", "Subject", "<p>Content</p>", 99);

        await send.Should().ThrowAsync<InvalidOperationException>().WithMessage("*chapter 99*");
        sent.Should().BeEmpty();
    }

    [Fact]
    public async Task SendEmailAsync_SingleAddress_Sends_One_To_And_No_Copies()
    {
        var (sender, sent) = CreateSender();

        await sender.SendEmailAsync("ana@ejemplo.com", "Asunto", "<p>Hola</p>");

        var message = sent.Should().ContainSingle().Subject;
        message.Recipients.To.Should().ContainSingle().Which.Address.Should().Be("<ana@ejemplo.com>");
        message.Recipients.CC.Should().BeEmpty();
        message.Recipients.BCC.Should().BeEmpty();
        message.Attachments.Should().BeEmpty();
        message.Content.Subject.Should().Be("Asunto");
        message.Content.Html.Should().Be("<p>Hola</p>");
    }

    [Fact]
    public async Task SendEmailAsync_Passes_Cc_And_Bcc_Without_Attachments()
    {
        var (sender, sent) = CreateSender();

        await sender.SendEmailAsync(
            [new Recipient("ana@ejemplo.com")],
            [new Recipient("luis@ejemplo.com", "Luis Perez")],
            [new Recipient("marta@ejemplo.com", "Marta Gomez")],
            "Nuevo documento disponible",
            "<p>Ver historial</p>");

        var message = sent.Should().ContainSingle().Subject;
        message.Recipients.To.Should().ContainSingle().Which.Address.Should().Be("<ana@ejemplo.com>");
        message.Recipients.CC.Should().ContainSingle().Which.Address.Should().Be("<luis@ejemplo.com>");
        message.Recipients.CC.Single().DisplayName.Should().Be("\"Luis Perez\"");
        message.Recipients.BCC.Should().ContainSingle().Which.Address.Should().Be("<marta@ejemplo.com>");
        message.Recipients.BCC.Single().DisplayName.Should().Be("\"Marta Gomez\"");
        message.Attachments.Should().BeEmpty();
    }

    private static (EmailMessageSender Sender, List<EmailMessage> Sent) CreateSender()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Email:ProvisionedDomains:0"] = "fonbec.test",
            ["Email:IdentitySenderAddress"] = "from@fonbec.test",
        }).Build();
        var domains = new ProvisionedEmailDomains(configuration);
        var addresses = new ChapterSenderAddressProvider(domains, NullLogger<ChapterSenderAddressProvider>.Instance);
        addresses.SetSenderAddress(1, "north@fonbec.test");
        addresses.SetSenderAddress(2, "south@fonbec.test");

        var sent = new List<EmailMessage>();

        // The access key is the base64 encoding of the word "test".
        // The constructor requires the access key to be valid base64.
        var client = Substitute.For<EmailClient>(
            "endpoint=https://contoso.communication.azure.com/;accesskey=dGVzdA==");
        client
            .SendAsync(Arg.Any<WaitUntil>(), Arg.Do<EmailMessage>(sent.Add), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<EmailSendOperation>(null!));

        var sender = new EmailMessageSender(configuration, NullLogger<EmailMessageSender>.Instance, client, addresses, domains);
        return (sender, sent);
    }
}