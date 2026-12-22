using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace LidDock.Core.Models;

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(appSettings))]
[JsonSerializable(typeof(gitHubReleaseInfo))]
internal partial class appSettingsJsonContext : JsonSerializerContext
{
}

public sealed class damagedSettingsException(string path, JsonException cause)
    : IOException(uiText.vietnamese ? $"Tệp cài đặt bị hỏng hoặc không tương thích: {path}"
                                  : $"The settings file is damaged or incompatible: {path}", cause)
{
}

internal sealed class settingsStore(string path, Func<bool?>? readInstallerChoice = null,
    Action<appSettings, bool, bool>? onSaved = null)
{
    private readonly string mutexName = "LidDock_Settings_" + Convert.ToHexString(
        SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToUpperInvariant())));

    internal bool tryLoad(out appSettings settings)
    {
        try
        {
            settings = access(null, false);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.TraceError(ex.Message);
            settings = new appSettings();
            return false;
        }
    }

    internal appSettings update(Action<appSettings> mutate, bool recover = false)
    {
        ArgumentNullException.ThrowIfNull(mutate);
        return access(mutate, recover);
    }

    private appSettings access(Action<appSettings>? mutate, bool recover)
    {
        using var mutex = new Mutex(mutexName, new NamedWaitHandleOptions { CurrentSessionOnly = false });
        try
        {
            if (!mutex.WaitOne(TimeSpan.FromSeconds(5)))
            {
                throw new IOException(uiText.pick("Timed out waiting for another LidDock settings update.",
                    "Đã hết thời gian chờ LidDock cập nhật cài đặt."));
            }
        }
        catch (AbandonedMutexException)
        {
        }

        try
        {
            return readModifyWrite(mutate, recover);
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }

    private appSettings readModifyWrite(Action<appSettings>? mutate, bool recover)
    {
        var typeInfo = appSettingsJsonContext.Default.appSettings;
        appSettings? settings = null;
        var damaged = false;
        try
        {
            using var stream = File.OpenRead(path);
            settings = JsonSerializer.Deserialize(stream, typeInfo) ?? throw new JsonException();
            if (!Enum.IsDefined(settings.activeProfile))
            {
                throw new JsonException("Unknown operational profile.");
            }
            settings.allowedDisplayPaths ??= [];
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
        }
        catch (JsonException ex)
        {
            if (!recover)
            {
                throw new damagedSettingsException(path, ex);
            }
            damaged = true;
            settings = null;
        }

        var installerChoice = readInstallerChoice?.Invoke();
        if (settings != null && mutate == null && !installerChoice.HasValue)
        {
            return settings;
        }

        var original = settings == null ? null : JsonSerializer.SerializeToUtf8Bytes(settings, typeInfo);
        settings ??= new appSettings();
        if (installerChoice.HasValue)
        {
            settings.startWithWindows = installerChoice.Value;
        }
        mutate?.Invoke(settings);
        var json = JsonSerializer.SerializeToUtf8Bytes(settings, typeInfo);
        var changed = original == null || !original.AsSpan().SequenceEqual(json);
        if (changed)
        {
            writeSettings(json, damaged);
        }
        if (changed || installerChoice.HasValue)
        {
            onSaved?.Invoke(settings, installerChoice.HasValue, changed);
        }
        return settings;
    }

    private void writeSettings(byte[] json, bool damaged)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var uniquePath = $"{path}.{Guid.NewGuid():N}";
        var tempPath = uniquePath + ".tmp";
        try
        {
            File.WriteAllBytes(tempPath, json);
            if (damaged)
            {
                File.Replace(tempPath, path, uniquePath + ".bak");
            }
            else
            {
                File.Move(tempPath, path, true);
            }
        }
        catch
        {
            File.Delete(tempPath);
            throw;
        }
    }
}

public static class settingsManager
{
    [DllImport("user32.dll", EntryPoint = "RegisterWindowMessageW", CharSet = CharSet.Unicode)]
    private static extern uint registerWindowMessage(string lpString);

    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    private static extern bool postMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    private static uint settingsMessageId;
    private const int hwndBroadcast = 0xffff;

    private static void broadcastSettingsChanged()
    {
        try
        {
            if (settingsMessageId == 0)
            {
                settingsMessageId = registerWindowMessage("LidDock_SettingsChanged_Event");
            }
            if (settingsMessageId != 0)
            {
                postMessage((IntPtr)hwndBroadcast, settingsMessageId, IntPtr.Zero, IntPtr.Zero);
            }
        }
        catch
        {
        }
    }

    private static readonly string settingsDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "LidDock");

    private static readonly string settingsFilePath = Path.Combine(settingsDirectory, "settings.json");
    private const string runRegistryKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string appName = "LidDock";

    private static readonly settingsStore store = new(settingsFilePath, readInstallerChoice, applySavedSettings);

    public static appSettings loadSettings()
    {
        tryLoadSettings(out var settings);
        return settings;
    }

    public static bool tryLoadSettings(out appSettings settings) => store.tryLoad(out settings);

    public static appSettings updateSettings(Action<appSettings> mutate) => store.update(mutate);

    public static appSettings recoverSettings(Action<appSettings> mutate) => store.update(mutate, recover: true);

    private static bool? readInstallerChoice()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\LidDock");
            return key?.GetValue("StartWithWindows") is int choice ? choice != 0 : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Trace.TraceError(ex.Message);
            return null;
        }
    }

    private static void applySavedSettings(appSettings settings, bool consumeInstallerChoice, bool changed)
    {
        if (consumeInstallerChoice)
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\LidDock", true);
                key?.DeleteValue("StartWithWindows", false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                Trace.TraceError(ex.Message);
            }
        }

        updateAutoStartRegistry(settings.startWithWindows);
        if (changed)
        {
            broadcastSettingsChanged();
        }
    }

    public static string getPermanentDaemonPath()
    {
        try
        {
            using var appKey = Registry.CurrentUser.OpenSubKey(@"Software\LidDock");
            if (appKey?.GetValue("DaemonPath") is string savedPath && File.Exists(savedPath))
            {
                return savedPath;
            }
        }
        catch
        {
        }

        var currentProcessPath = Environment.ProcessPath;
        if (!string.IsNullOrEmpty(currentProcessPath))
        {
            var currentDir = Path.GetDirectoryName(currentProcessPath);
            if (!string.IsNullOrEmpty(currentDir))
            {
                var daemonInSameDir = Path.Combine(currentDir, "LidDock.exe");
                if (File.Exists(daemonInSameDir))
                {
                    return daemonInSameDir;
                }

                var daemonInSubDir = Path.Combine(currentDir, "_daemon", "LidDock.exe");
                if (File.Exists(daemonInSubDir))
                {
                    return daemonInSubDir;
                }
            }
        }

        var baseDir = AppContext.BaseDirectory;
        var daemonInBaseDir = Path.Combine(baseDir, "LidDock.exe");
        if (File.Exists(daemonInBaseDir))
        {
            return daemonInBaseDir;
        }

        var daemonInBaseSubDir = Path.Combine(baseDir, "_daemon", "LidDock.exe");
        if (File.Exists(daemonInBaseSubDir))
        {
            return daemonInBaseSubDir;
        }

        var legacyAppDataDaemon = Path.Combine(settingsDirectory, "LidDock.exe");
        if (File.Exists(legacyAppDataDaemon))
        {
            return legacyAppDataDaemon;
        }

        return Path.Combine(baseDir, "LidDock.exe");
    }

    public static void ensurePermanentInstallation()
    {
        try
        {
            var oldPortablePath = Path.Combine(settingsDirectory, "LidDock.exe");
            var daemonPath = getPermanentDaemonPath();
            if (!string.IsNullOrEmpty(daemonPath) &&
                !string.Equals(daemonPath, oldPortablePath, StringComparison.OrdinalIgnoreCase) &&
                File.Exists(oldPortablePath))
            {
                File.Delete(oldPortablePath);
            }
        }
        catch
        {
        }
    }

    private static string? cachedAutoStartCommand;

    public static void updateAutoStartRegistry(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(runRegistryKey, true);
            if (key == null)
            {
                return;
            }

            var currentValue = key.GetValue(appName) as string;
            if (enable)
            {
                if (cachedAutoStartCommand == null)
                {
                    ensurePermanentInstallation();
                    var daemonPath = getPermanentDaemonPath();
                    if (!string.IsNullOrEmpty(daemonPath) && File.Exists(daemonPath))
                    {
                        cachedAutoStartCommand = $"\"{daemonPath}\" --minimized";
                    }
                }

                if (cachedAutoStartCommand != null && !string.Equals(currentValue, cachedAutoStartCommand, StringComparison.Ordinal))
                {
                    key.SetValue(appName, cachedAutoStartCommand);
                }
            }
            else if (currentValue != null)
            {
                key.DeleteValue(appName, false);
            }
        }
        catch
        {
        }
    }

    public static void performUninstall(bool keepSettings = false, bool keepPowerBackup = false)
    {
        try
        {
            using var runKey = Registry.CurrentUser.OpenSubKey(runRegistryKey, true);
            runKey?.DeleteValue(appName, false);
        }
        catch
        {
        }

        try
        {
            if (keepPowerBackup)
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\LidDock", true);
                if (key != null)
                {
                    foreach (var name in key.GetValueNames())
                    {
                        key.DeleteValue(name, false);
                    }
                    foreach (var name in key.GetSubKeyNames())
                    {
                        if (!string.Equals(name, "Backup", StringComparison.OrdinalIgnoreCase))
                        {
                            key.DeleteSubKeyTree(name, false);
                        }
                    }
                }
            }
            else
            {
                Registry.CurrentUser.DeleteSubKeyTree(@"Software\LidDock", false);
            }
        }
        catch
        {
        }

        try
        {
            var localDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "LidDock");
            if (Directory.Exists(localDir))
            {
                Directory.Delete(localDir, true);
            }
        }
        catch
        {
        }

        if (!keepSettings)
        {
            try
            {
                if (Directory.Exists(settingsDirectory))
                {
                    Directory.Delete(settingsDirectory, true);
                }
            }
            catch
            {
            }
        }
    }

    public static string getSettingsFilePath() => settingsFilePath;
}
