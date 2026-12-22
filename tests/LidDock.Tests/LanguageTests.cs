using System.Net;
using LidDock.Core.Models;
using LidDock.Core.Services;
using LidDock.Windows.Watchers;
using Xunit;

namespace LidDock.Tests;

[CollectionDefinition("Language", DisableParallelization = true)]
public class languageCollection { }

[Collection("Language")]
public class languageTests
{
    [Fact]
    public async Task switchingLanguageUpdatesExistingLabelsWithoutRenamingDevices()
    {
        var unnamed = displayWatcher.createDisplay(displayTechnology.hdmi, null, "a");
        var named = displayWatcher.createDisplay(displayTechnology.hdmi, "Studio Display", "b");
        using var client = new HttpClient(new fakeHttpMessageHandler("", HttpStatusCode.NotFound));
        using var checker = new updateChecker(client);
        var result = await checker.checkForUpdatesAsync(new Version(1, 0));
        var changes = 0;
        void changed() => changes++;
        uiText.languageChanged += changed;
        try
        {
            uiText.vietnamese = true;
            uiText.vietnamese = true;
            Assert.Equal("Màn hình ngoài", unnamed.friendlyName);
            Assert.Equal("Studio Display", named.friendlyName);
            Assert.Equal("Đã đóng", displayFormatters.formatLidState(lidState.closed));
            Assert.Contains("Máy chủ", result.errorMessage);
            Assert.Contains("404", result.errorMessage);
            uiText.vietnamese = false;
            Assert.Equal("Closed", displayFormatters.formatLidState(lidState.closed));
            Assert.Equal("External Monitor", unnamed.friendlyName);
            Assert.Equal("Server responded with 404", result.errorMessage);
            Assert.Equal(2, changes);
        }
        finally
        {
            uiText.languageChanged -= changed;
            uiText.vietnamese = false;
        }
    }
}
