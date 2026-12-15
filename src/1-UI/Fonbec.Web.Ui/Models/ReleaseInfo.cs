namespace Fonbec.Web.Ui.Models;

public sealed class ReleaseInfo
{
    public bool IsReleaseInfoPresent { get; internal set; }

    public string Version { get; init; } = string.Empty;

    public string Commit { get; init; } = string.Empty;

    public string Tag { get; init; } = string.Empty;

    // DateTimeOffset is appropriate because version.json contains a UTC timestamp
    public DateTimeOffset ReleasedOn { get; init; }
}