using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Fonbec.Web.Logic.Email;

public interface IChapterSenderAddressProvider
{
    string GetSenderAddress(long chapterId);
    void SetSenderAddress(long chapterId, string emailAddress);
    void RemoveChapter(long chapterId);
}

public sealed class ChapterSenderAddressProvider(
    ProvisionedEmailDomains domains,
    ILogger<ChapterSenderAddressProvider> logger) : IChapterSenderAddressProvider
{
    private readonly ConcurrentDictionary<long, string> _addresses = new();

    public string GetSenderAddress(long chapterId)
    {
        if (_addresses.TryGetValue(chapterId, out var address))
        {
            return address;
        }

        logger.LogError("No sender email address is cached for chapter {ChapterId}", chapterId);
        throw new InvalidOperationException($"No sender email address is cached for chapter {chapterId}.");
    }

    public void SetSenderAddress(long chapterId, string emailAddress)
    {
        domains.ValidateAddress(emailAddress);
        _addresses[chapterId] = emailAddress;
    }

    public void RemoveChapter(long chapterId) => _addresses.TryRemove(chapterId, out _);
}