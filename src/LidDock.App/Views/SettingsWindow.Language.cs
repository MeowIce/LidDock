using System.Windows;
using LidDock.Core.Models;

namespace LidDock.App.Views;

public partial class SettingsWindow
{
    internal static void applyLanguage(ResourceDictionary resources)
    {
        resources["settingsLanguage"] = uiText.pick("Language", "Ngôn ngữ");
        resources["settingsMinutes"] = uiText.pick("Minutes", "Phút");
        resources["settingsHours"] = uiText.pick("Hours", "Giờ");
        resources["settingsTitle"] = uiText.pick("LidDock Settings", "Cài đặt LidDock");
        resources["settingsSummary"] = uiText.pick("Manage Clamshell mode, display triggers, safety timers and power behavior.", "Quản lý chế độ gập máy, màn hình ngoài, thời gian chờ và nguồn điện.");
        resources["settingsGeneral"] = uiText.pick("General", "Chung");
        resources["settingsGeneralIntro"] = uiText.pick("Core controls: turn LidDock on and decide whether it starts with Windows.", "Bật hoặc tắt LidDock và chọn cách khởi động ứng dụng.");
        resources["settingsEnable"] = uiText.pick("Use LidDock", "Dùng LidDock");
        resources["settingsStartup"] = uiText.pick("Start with Windows", "Khởi động cùng Windows");
        resources["settingsStartupNote"] = uiText.pick("Run LidDock automatically on system startup and minimize to the system tray.", "Tự động chạy LidDock trong khay hệ thống khi Windows khởi động.");
        resources["settingsProfiles"] = uiText.pick("Profiles", "Cấu hình");
        resources["settingsProfilesIntro"] = uiText.pick("Pick when clamshell mode should apply. Presets cover common setups; Custom exposes the rules.", "Chọn điều kiện để bật chế độ gập máy. Bạn có thể dùng cấu hình có sẵn hoặc tự đặt quy tắc.");
        resources["settingsSmart"] = uiText.pick("Smart Docked (Recommended)", "Tự động khi kết nối (khuyên dùng)");
        resources["settingsSmartNote"] = uiText.pick("Clamshell mode activates automatically when docked and switches back to normal sleep when undocked.", "Tự bật chế độ gập máy khi kết nối màn hình ngoài và khôi phục cài đặt ngủ khi ngắt kết nối.");
        resources["settingsAc"] = uiText.pick("AC Power Only", "Chỉ dùng nguồn điện");
        resources["settingsAcNote"] = uiText.pick("Clamshell mode is strictly restricted to wall power connection to preserve battery health.", "Chỉ cho phép dùng máy khi gập nắp nếu đang cắm sạc để tiết kiệm pin.");
        resources["settingsAlways"] = uiText.pick("Always Clamshell", "Luôn cho phép gập máy");
        resources["settingsAlwaysNote"] = uiText.pick("Clamshell mode remains active whenever an external monitor is attached, even on battery.", "Giữ máy hoạt động khi gập nắp nếu có màn hình ngoài, kể cả khi dùng pin.");
        resources["settingsCustom"] = uiText.pick("Custom", "Tùy chỉnh");
        resources["settingsCustomNote"] = uiText.pick("Define your own rules: choose whether AC power is required and the battery level that disengages clamshell mode.", "Chọn có bắt buộc cắm sạc hay không và đặt ngưỡng pin để tắt chế độ gập máy.");
        resources["settingsRequireAc"] = uiText.pick("Require AC Power", "Yêu cầu cắm sạc");
        resources["settingsRequireAcNote"] = uiText.pick("When enabled, clamshell mode is active only while the laptop is plugged in. The battery threshold below applies when this is off.", "Khi bật, chế độ gập máy chỉ hoạt động khi cắm sạc. Ngưỡng pin bên dưới chỉ áp dụng khi tắt tùy chọn này.");
        resources["settingsBatteryLimit"] = uiText.pick("Minimum Battery Threshold for Clamshell", "Mức pin tối thiểu cho chế độ gập máy");
        resources["settingsDisplays"] = uiText.pick("Display Detection", "Màn hình");
        resources["settingsDisplaysIntro"] = uiText.pick("Choose which connected displays count as a dock and can trigger clamshell mode.", "Chọn những màn hình có thể kích hoạt chế độ gập máy khi kết nối.");
        resources["settingsRequireDisplay"] = uiText.pick("Require External Display", "Yêu cầu màn hình ngoài");
        resources["settingsSkipVirtual"] = uiText.pick("Ignore Virtual Displays (RDP, Parsec, Virtual Drivers)", "Bỏ qua màn hình ảo (RDP, Parsec, trình điều khiển ảo)");
        resources["settingsSkipWireless"] = uiText.pick("Ignore Wireless Displays (Miracast)", "Bỏ qua màn hình không dây (Miracast)");
        resources["settingsSelectedOnly"] = uiText.pick("Only trigger on selected displays", "Chỉ kích hoạt với màn hình đã chọn");
        resources["settingsNoDisplay"] = uiText.pick("No external display connected.", "Chưa kết nối màn hình ngoài.");
        resources["settingsSafety"] = uiText.pick("Safety & Delay", "An toàn");
        resources["settingsSafetyIntro"] = uiText.pick("Set the grace period and battery protection used before the laptop is allowed to sleep.", "Đặt thời gian chờ trước khi ngủ và mức pin tối thiểu cho chế độ gập máy.");
        resources["settingsGrace"] = uiText.pick("Enable grace period before sleep on disconnect", "Bật thời gian chờ trước khi ngủ khi mất kết nối");
        resources["settingsDelay"] = uiText.pick("Disconnect Grace Delay", "Thời gian chờ khi mất kết nối");
        resources["settingsAwakeIntro"] = uiText.pick("Keep the laptop awake on demand, or automatically while a chosen app is running.", "Giữ máy thức theo yêu cầu hoặc tự động khi ứng dụng đã chọn đang chạy.");
        resources["settingsAwakeDuration"] = uiText.pick("Amphetawin Duration", "Thời gian giữ máy thức");
        resources["settingsInfinite"] = uiText.pick("Infinite", "Không giới hạn");
        resources["settingsAutoAwake"] = uiText.pick("Start Amphetawin automatically with an app", "Tự động bật Amphetawin khi mở ứng dụng");
        resources["settingsApplication"] = uiText.pick("Application", "Ứng dụng");
        resources["settingsChooseApp"] = uiText.pick("Choose App...", "Chọn ứng dụng...");
        resources["settingsClear"] = uiText.pick("Clear", "Bỏ chọn");
        resources["settingsDuration"] = uiText.pick("Duration", "Thời lượng");
        resources["settingsTimed"] = uiText.pick("Timed", "Có thời hạn");
        resources["settingsEmergency"] = uiText.pick("Emergency Fallback", "Thời hạn ngủ bắt buộc");
        resources["settingsAbout"] = uiText.pick("About", "Giới thiệu");
        resources["settingsAboutIntro"] = uiText.pick("App details, version information and update controls.", "Thông tin ứng dụng, phiên bản và cài đặt cập nhật.");
        resources["settingsTagline"] = uiText.pick("Smart Clamshell Mode for Windows 11", "Chế độ gập máy thông minh cho Windows 11");
        resources["settingsDescription"] = uiText.pick("Brings seamless macOS-style Clamshell Mode experience to Windows laptops.", "Mang trải nghiệm gập máy như trên macOS đến máy tính xách tay Windows.");
        resources["settingsVersion"] = uiText.pick("Version", "Phiên bản");
        resources["settingsAuthor"] = uiText.pick("Author", "Tác giả");
        resources["settingsRepository"] = uiText.pick("GitHub Repository", "Kho mã GitHub");
        resources["settingsUpdates"] = uiText.pick("Software Updates", "Cập nhật phần mềm");
        resources["settingsCheckUpdates"] = uiText.pick("Check for Updates", "Kiểm tra cập nhật");
        resources["settingsDownload"] = uiText.pick("Download latest release on GitHub", "Tải phiên bản mới nhất trên GitHub");
        resources["settingsAutoUpdates"] = uiText.pick("Automatically check for updates", "Tự động kiểm tra cập nhật");
        resources["settingsDiagnostics"] = uiText.pick("Diagnostics", "Chẩn đoán");
        resources["settingsSaveClose"] = uiText.pick("Save & Close", "Lưu và đóng");
    }
}
