using System;
using System.Text.Json.Serialization;

namespace LidDock.Core.Models;

public class gitHubReleaseInfo
{
    [JsonPropertyName("tag_name")]
    public string tagName { get; set; } = string.Empty;

    [JsonPropertyName("html_url")]
    public string htmlUrl { get; set; } = string.Empty;
}

public class appUpdateResult
{
    public bool isUpdateAvailable { get; }
    public Version? latestVersion { get; }
    public string releaseUrl { get; }
    private readonly string? englishError;
    private readonly string? vietnameseError;
    public string? errorMessage => uiText.vietnamese ? vietnameseError ?? englishError : englishError;

    public appUpdateResult(bool isUpdateAvailable, Version? latestVersion, string releaseUrl, string? errorMessage = null, string? vietnameseError = null)
    {
        this.isUpdateAvailable = isUpdateAvailable;
        this.latestVersion = latestVersion;
        this.releaseUrl = releaseUrl;
        englishError = errorMessage;
        this.vietnameseError = vietnameseError;
    }
}
