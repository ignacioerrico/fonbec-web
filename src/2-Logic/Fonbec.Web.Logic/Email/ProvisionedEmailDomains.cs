using System.ComponentModel.DataAnnotations;
using System.Net.Mail;
using System.Text.RegularExpressions;
using Fonbec.Web.DataAccess.Constants;
using Microsoft.Extensions.Configuration;

namespace Fonbec.Web.Logic.Email;

public sealed partial class ProvisionedEmailDomains
{
    // Regex for validating the local part of an email address (user, the part before the @)
    // Something like first.last+tag, but not first..last, .first, or first..
    [GeneratedRegex(@"^[a-zA-Z0-9!#$%&'*+/=?^_`{|}~-]+(?:\.[a-zA-Z0-9!#$%&'*+/=?^_`{|}~-]+)*$")]
    private static partial Regex LocalPartRegex();
    
    // Regex for validating a domain label (part of the domain between dots).
    // (RFC 1035 / 1123 host label, as used in DNS names and the domain part of an email)
    [GeneratedRegex(@"^[a-zA-Z0-9](?:[a-zA-Z0-9-]*[a-zA-Z0-9])?$")]
    private static partial Regex DomainRegex();

    private readonly HashSet<string> _domains;

    public ProvisionedEmailDomains(IConfiguration configuration)
    {
        var domains = configuration.GetSection("Email:ProvisionedDomains").Get<string[]>() ?? [];
        if (domains.Length == 0 || domains.Any(domain => !IsValidDomain(domain)))
        {
            throw new InvalidOperationException(
                "Email:ProvisionedDomains must contain at least one valid, non-empty DNS domain.");
        }

        _domains = domains.ToHashSet(StringComparer.OrdinalIgnoreCase);
        Domains = Array.AsReadOnly(_domains.Order(StringComparer.OrdinalIgnoreCase).ToArray());
        DefaultSenderAddress = configuration["Email:DefaultSenderAddress"];
        IdentitySenderAddress = configuration["Email:IdentitySenderAddress"];
        if (DefaultSenderAddress is not null)
        {
            ValidateConfiguredAddress(DefaultSenderAddress, "Email:DefaultSenderAddress");
        }

        if (IdentitySenderAddress is not null)
        {
            ValidateConfiguredAddress(IdentitySenderAddress, "Email:IdentitySenderAddress");
        }
    }

    public IReadOnlyList<string> Domains { get; }
    public string? DefaultSenderAddress { get; }
    public string? IdentitySenderAddress { get; }

    public string BuildAddress(string? localPart, string? domain)
    {
        var address = $"{localPart}@{domain}";
        ValidateAddress(address);
        return address;
    }

    public void ValidateAddress(string? address)
    {
        if (string.IsNullOrWhiteSpace(address)
            || address.Length > MaxLength.EmailAddress.CompleteAddress
            || !MailAddress.TryCreate(address, out var parsed)
            || parsed.Address != address
            || parsed.User.Length > MaxLength.EmailAddress.LocalPart
            || !LocalPartRegex().IsMatch(parsed.User)
            || !_domains.Contains(parsed.Host))
        {
            throw new ValidationException("SenderEmailAddressInvalid");
        }
    }

    private static bool IsValidDomain(string? domain) =>
        domain is { Length: > 0 and <= MaxLength.EmailAddress.Domain }
        && domain.Contains('.')
        && domain.Split('.').All(label => label.Length is > 0 and <= MaxLength.EmailAddress.IndividualDomain
            && DomainRegex().IsMatch(label));

    private void ValidateConfiguredAddress(string address, string key)
    {
        try
        {
            ValidateAddress(address);
        }
        catch (ValidationException ex)
        {
            throw new InvalidOperationException($"{key} must be a valid address using a provisioned domain.", ex);
        }
    }
}