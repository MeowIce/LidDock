namespace LidDock.Core.Models;

public static class displayFormatters
{
    public static string formatClamshellState(clamshellState state)
    {
        return state switch
        {
            clamshellState.normalMode => uiText.pick("Standard (Undocked)", "Bình thường"),
            clamshellState.dockedLidOpen => uiText.pick("Docked (Lid Open)", "Đã kết nối (mở nắp)"),
            clamshellState.clamshellActive => uiText.pick("Clamshell Active", "Đang dùng chế độ gập máy"),
            clamshellState.disconnectPending => uiText.pick("Disconnect Grace Period", "Chờ kết nối lại"),
            clamshellState.enteringSleep => uiText.pick("Entering Sleep Mode", "Đang chuyển sang chế độ ngủ"),
            clamshellState.sleepFailed => uiText.pick("Sleep Failed", "Không thể chuyển sang chế độ ngủ"),
            _ => uiText.pick("Unknown", "Không rõ")
        };
    }

    public static string formatLidState(lidState state)
    {
        return state switch
        {
            lidState.open => uiText.pick("Open", "Đang mở"),
            lidState.closed => uiText.pick("Closed", "Đã đóng"),
            _ => uiText.pick("Unknown Sensor", "Không rõ trạng thái nắp")
        };
    }

    public static string formatPowerSource(systemPowerInfo power)
    {
        var source = power.powerSource switch
        {
            powerSourceType.acPower => uiText.pick("AC Connected", "Đã cắm sạc"),
            powerSourceType.battery => uiText.pick("Battery", "Dùng pin"),
            _ => uiText.pick("Unknown", "Không rõ")
        };
        return power.isCharging && power.powerSource != powerSourceType.unknown
            ? source + uiText.pick(" (Charging)", " (đang sạc)") : source;
    }

    public static string formatDisplayTechnology(displayTechnology tech)
    {
        return tech switch
        {
            displayTechnology.vga => "VGA",
            displayTechnology.sVideo => "S-Video",
            displayTechnology.dvi => "DVI",
            displayTechnology.hdmi => "HDMI",
            displayTechnology.lvds => uiText.pick("LVDS (Internal)", "LVDS (tích hợp)"),
            displayTechnology.displayPortExternal => "DisplayPort",
            displayTechnology.displayPortEmbedded => uiText.pick("eDP (Internal)", "eDP (tích hợp)"),
            displayTechnology.internalDisplay => uiText.pick("Internal Display", "Màn hình tích hợp"),
            displayTechnology.udiExternal => uiText.pick("UDI External", "UDI ngoài"),
            displayTechnology.udiEmbedded => uiText.pick("UDI Embedded", "UDI tích hợp"),
            displayTechnology.indirectWired => uiText.pick("USB-C / Thunderbolt Dock", "Dock USB-C / Thunderbolt"),
            displayTechnology.indirectVirtual => uiText.pick("Virtual Display Driver", "Trình điều khiển màn hình ảo"),
            displayTechnology.miracast => uiText.pick("Wireless (Miracast)", "Không dây (Miracast)"),
            _ => uiText.pick("External Monitor", "Màn hình ngoài")
        };
    }
}
