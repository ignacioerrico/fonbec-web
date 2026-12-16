using System.Text.Json;
using Fonbec.Web.Ui.Models;

namespace Fonbec.Web.Ui.Configuration;

public sealed class ReleaseInfoLoader
{
    public ReleaseInfo Info { get; }

    public ReleaseInfoLoader(
        IWebHostEnvironment environment,
        ILogger<ReleaseInfoLoader> logger)
    {
        var path = Path.Combine(environment.WebRootPath, "version.json");

        try
        {
            using var stream = File.OpenRead(path);

            var info = JsonSerializer.Deserialize<ReleaseInfo>(
                stream,
                JsonSerializerOptions.Web);

            if (info is null
                || string.IsNullOrWhiteSpace(info.Version)
                || info.ReleasedOn == default)
            {
                throw new InvalidDataException("Release information is missing or invalid.");
            }

            info.IsReleaseInfoPresent = true;
            Info = info;
        }
        catch (Exception ex) when (
            ex is IOException
            or UnauthorizedAccessException
            or JsonException
            or InvalidDataException)
        {
            logger.LogWarning(
                ex,
                "Could not load release information from {Path}",
                path);

            Info = new ReleaseInfo();
        }
    }
}