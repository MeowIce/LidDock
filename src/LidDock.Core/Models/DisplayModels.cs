namespace LidDock.Core.Models;

public enum displayTechnology : uint
{
    other = 4294967295,
    vga = 0,
    sVideo = 1,
    dvi = 4,
    hdmi = 5,
    lvds = 6,
    displayPortExternal = 10,
    displayPortEmbedded = 11,
    udiExternal = 12,
    udiEmbedded = 13,
    sdTvDongle = 14,
    miracast = 15,
    indirectWired = 16,
    indirectVirtual = 17,
    internalDisplay = 0x80000000
}

public record physicalDisplayInfo(
    string? monitorName,
    displayTechnology technology,
    bool isInternal,
    bool isVirtual,
    string devicePath)
{
    public string friendlyName => !string.IsNullOrWhiteSpace(monitorName) ? monitorName
        : isInternal ? uiText.pick("Internal Display", "Màn hình tích hợp") : uiText.pick("External Monitor", "Màn hình ngoài");
    public string formattedTechnology => displayFormatters.formatDisplayTechnology(technology);
}
