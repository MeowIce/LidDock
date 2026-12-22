using System;
using System.Collections.Generic;
using System.Text;
using LidDock.Core.Models;

namespace LidDock.Diagnostics;

public class systemDiagnosticsSnapshot
{
    public DateTime snapshotTime { get; set; } = DateTime.Now;
    public string osVersion { get; set; } = Environment.OSVersion.ToString();
    public bool is64BitOperatingSystem { get; set; } = Environment.Is64BitOperatingSystem;
    public clamshellState currentClamshellState { get; set; }
    public lidState currentLidState { get; set; }
    public systemPowerInfo currentPowerInfo { get; set; } = new systemPowerInfo(powerSourceType.unknown, 0, false);
    public uint? originalAcLidAction { get; set; }
    public uint? originalDcLidAction { get; set; }
    public uint? currentAcLidAction { get; set; }
    public IReadOnlyList<physicalDisplayInfo> connectedDisplays { get; set; } = Array.Empty<physicalDisplayInfo>();

    public string toFormattedText()
    {
        var sb = new StringBuilder();
        sb.AppendLine(uiText.pick("LidDock System Diagnostics Report", "Báo cáo chẩn đoán hệ thống LidDock"));
        sb.AppendLine("----------------------------------------");
        sb.AppendLine($"{uiText.pick("Timestamp", "Thời điểm")}: {snapshotTime:yyyy-MM-dd HH:mm:ss}");
        sb.AppendLine($"{uiText.pick("OS Version", "Phiên bản hệ điều hành")}: {osVersion} ({(is64BitOperatingSystem ? "64-bit" : "32-bit")})");
        sb.AppendLine($"{uiText.pick("Machine Name", "Tên máy tính")}: {Environment.MachineName}");
        sb.AppendLine();
        sb.AppendLine(uiText.pick("State & Power Status", "Trạng thái máy và nguồn điện"));
        sb.AppendLine("----------------------------------------");
        sb.AppendLine($"{uiText.pick("Clamshell State", "Trạng thái chế độ gập máy")}: {displayFormatters.formatClamshellState(currentClamshellState)}");
        sb.AppendLine($"{uiText.pick("Lid State", "Trạng thái nắp máy")}: {displayFormatters.formatLidState(currentLidState)}");
        sb.AppendLine($"{uiText.pick("Power Source", "Nguồn điện")}: {displayFormatters.formatPowerSource(currentPowerInfo)}");
        sb.AppendLine($"{uiText.pick("Battery Percent", "Phần trăm pin")}: {currentPowerInfo.batteryPercent}%");
        sb.AppendLine($"{uiText.pick("Is Charging", "Đang sạc")}: {formatBoolean(currentPowerInfo.isCharging)}");
        sb.AppendLine();
        sb.AppendLine(uiText.pick("Windows Power Plan Settings", "Cài đặt nguồn điện của Windows"));
        sb.AppendLine("----------------------------------------");
        sb.AppendLine($"{uiText.pick("Original AC Lid Action", "Thao tác ban đầu khi gập máy lúc cắm điện")}: {formatLidAction(originalAcLidAction)}");
        sb.AppendLine($"{uiText.pick("Original DC Lid Action", "Thao tác ban đầu khi gập máy lúc dùng pin")}: {formatLidAction(originalDcLidAction)}");
        sb.AppendLine($"{uiText.pick("Current AC Lid Action", "Thao tác hiện tại khi gập máy lúc cắm điện")}: {formatLidAction(currentAcLidAction)}");
        sb.AppendLine();
        sb.AppendLine($"{uiText.pick("Connected Displays Count", "Số màn hình đã kết nối")}: {connectedDisplays.Count}");
        sb.AppendLine("----------------------------------------");

        for (var i = 0; i < connectedDisplays.Count; i++)
        {
            var d = connectedDisplays[i];
            sb.AppendLine($"[{i + 1}] {d.friendlyName}");
            sb.AppendLine($"    {uiText.pick("Technology", "Công nghệ")}: {d.formattedTechnology}");
            sb.AppendLine($"    {uiText.pick("Is Internal", "Màn hình tích hợp")}: {formatBoolean(d.isInternal)}");
            sb.AppendLine($"    {uiText.pick("Is Virtual", "Màn hình ảo")}: {formatBoolean(d.isVirtual)}");
            sb.AppendLine($"    {uiText.pick("Device Path", "Đường dẫn thiết bị")}: {d.devicePath}");
        }

        return sb.ToString();
    }

    private static string formatBoolean(bool value) => value ? uiText.pick("True", "Có") : uiText.pick("False", "Không");

    private static string formatLidAction(uint? action)
    {
        return action switch
        {
            0 => uiText.pick("0 (Do nothing)", "0 (Không làm gì)"),
            1 => uiText.pick("1 (Sleep)", "1 (Ngủ)"),
            2 => uiText.pick("2 (Hibernate)", "2 (Ngủ đông)"),
            3 => uiText.pick("3 (Shut down)", "3 (Tắt máy)"),
            null => uiText.pick("Unknown", "Không rõ"),
            _ => action.ToString()!
        };
    }
}
