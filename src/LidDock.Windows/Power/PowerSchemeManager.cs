using System.Runtime.InteropServices;
using System.Security;
using Microsoft.Win32;
using LidDock.Core.Contracts;
using LidDock.Windows.Native;
using lidActions = (uint ac, uint dc);

namespace LidDock.Windows.Power;

public class powerSchemeManager : iPowerSchemeManager
{
    private readonly iPowerPlatform platform;
    private readonly object syncLock = new();
    private lidActions? original;
    private Guid? appliedScheme;
    public bool restoreOnDispose { get; set; }

    public powerSchemeManager() : this(new windowsPowerPlatform()) { }

    internal powerSchemeManager(iPowerPlatform platform) => this.platform = platform;

    public void backupOriginalSettings() => updatePlans(operation.backup);

    public bool applyClamshellAction(bool enableClamshell, bool applyToBattery) =>
        updatePlans(enableClamshell ? operation.apply : operation.restore, applyToBattery);

    public void restoreOriginalSettings() => tryRestoreOriginalSettings();

    public bool tryRestoreOriginalSettings() => updatePlans(operation.restore);

    private enum operation { backup, apply, restore }

    private bool updatePlans(operation mode, bool applyToBattery = false)
    {
        lock (syncLock)
        {
            try
            {
                var backups = platform.loadBackups(out var legacy);
                if (mode == operation.restore && backups.Count == 0 && legacy == default)
                {
                    original = null;
                    appliedScheme = null;
                    return true;
                }

                if (platform.getActiveScheme() is not Guid active) return false;
                if (legacy != default && !bindLegacyBackup(active, backups, legacy)) return false;

                var hasBackup = backups.TryGetValue(active, out var saved);
                original = hasBackup ? saved : null;
                if (mode == operation.backup)
                {
                    original ??= readActions(active);
                    return original.HasValue;
                }

                var restored = true;
                foreach (var (id, actions) in backups)
                {
                    if (id == active && mode == operation.apply) continue;
                    if (appliedScheme == id) appliedScheme = null;
                    if (!writeActions(id, actions) || (id == active && !activateIfCurrent(id)))
                    {
                        restored = false;
                        continue;
                    }
                    platform.removeBackup(id);
                }

                if (mode == operation.restore) return restored;
                if (readActions(active) is not { } current) return false;
                original ??= current;
                lidActions target = (0, applyToBattery ? 0 : original.Value.dc);
                if (current == target && (!hasBackup || appliedScheme == active)) return restored;

                appliedScheme = null;
                if (!hasBackup) platform.saveBackup(active, current);
                if (current != target && !writeActions(active, target)) return false;
                if (!activateIfCurrent(active)) return false;
                appliedScheme = active;
                return restored;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or SecurityException or InvalidDataException)
            {
                return false;
            }
        }
    }

    private bool bindLegacyBackup(Guid active, Dictionary<Guid, lidActions> backups, (uint? ac, uint? dc) legacy)
    {
        if (!backups.Values.Any(actions => (legacy.ac == null || legacy.ac == actions.ac) &&
                                           (legacy.dc == null || legacy.dc == actions.dc)))
        {
            if (backups.ContainsKey(active) || readActions(active) is not { } current) return false;
            lidActions saved = (legacy.ac ?? current.ac, legacy.dc ?? current.dc);
            if ((current.ac != 0 && current.ac != saved.ac) || (current.dc != 0 && current.dc != saved.dc)) return false;
            if (current != saved)
            {
                platform.saveBackup(active, saved);
                backups.Add(active, saved);
            }
        }
        platform.removeLegacyBackup();
        return true;
    }

    private lidActions? readActions(Guid id) =>
        platform.readAction(id, true) is uint ac && platform.readAction(id, false) is uint dc ? (ac, dc) : null;

    private bool writeActions(Guid id, lidActions actions) =>
        platform.writeAction(id, true, actions.ac) && platform.writeAction(id, false, actions.dc);

    private bool activateIfCurrent(Guid id) => platform.getActiveScheme() == id && platform.activate(id);

    public bool triggerImmediateSleep() => nativeMethods.setSuspendState(false, false, false);

    public uint? getOriginalAcLidAction() => original?.ac;
    public uint? getOriginalDcLidAction() => original?.dc;
    public uint? getCurrentAcLidAction() => platform.getActiveScheme() is Guid id ? platform.readAction(id, true) : null;

    void IDisposable.Dispose() => dispose();

    public void dispose()
    {
        if (restoreOnDispose) restoreOriginalSettings();
    }
}

internal interface iPowerPlatform
{
    Guid? getActiveScheme();
    uint? readAction(Guid id, bool ac);
    bool writeAction(Guid id, bool ac, uint action);
    bool activate(Guid id);
    Dictionary<Guid, lidActions> loadBackups(out (uint? ac, uint? dc) legacy);
    void saveBackup(Guid id, lidActions actions);
    void removeBackup(Guid id);
    void removeLegacyBackup();
}

internal sealed class windowsPowerPlatform : iPowerPlatform
{
    private const string registryBackupKey = @"Software\LidDock\Backup";
    private const string legacyAc = "OriginalAcLidAction";
    private const string legacyDc = "OriginalDcLidAction";

    public Guid? getActiveScheme()
    {
        if (nativeMethods.powerGetActiveScheme(IntPtr.Zero, out var ptr) != nativeConstants.errorSuccess || ptr == IntPtr.Zero)
            return null;
        var id = Marshal.PtrToStructure<Guid>(ptr);
        nativeMethods.localFree(ptr);
        return id;
    }

    public uint? readAction(Guid id, bool ac)
    {
        var subgroup = nativeConstants.guidSystemButtonSubgroup;
        var setting = nativeConstants.guidLidCloseAction;
        var result = ac
            ? nativeMethods.powerReadAcValueIndex(IntPtr.Zero, ref id, ref subgroup, ref setting, out var action)
            : nativeMethods.powerReadDcValueIndex(IntPtr.Zero, ref id, ref subgroup, ref setting, out action);
        return result == nativeConstants.errorSuccess ? action : null;
    }

    public bool writeAction(Guid id, bool ac, uint action)
    {
        var subgroup = nativeConstants.guidSystemButtonSubgroup;
        var setting = nativeConstants.guidLidCloseAction;
        var result = ac
            ? nativeMethods.powerWriteAcValueIndex(IntPtr.Zero, ref id, ref subgroup, ref setting, action)
            : nativeMethods.powerWriteDcValueIndex(IntPtr.Zero, ref id, ref subgroup, ref setting, action);
        return result == nativeConstants.errorSuccess;
    }

    public bool activate(Guid id) => nativeMethods.powerSetActiveScheme(IntPtr.Zero, ref id) == nativeConstants.errorSuccess;

    public Dictionary<Guid, lidActions> loadBackups(out (uint? ac, uint? dc) legacy)
    {
        legacy = default;
        var backups = new Dictionary<Guid, lidActions>();
        using var key = Registry.CurrentUser.OpenSubKey(registryBackupKey);
        if (key == null) return backups;
        foreach (var name in key.GetValueNames())
        {
            var value = key.GetValue(name);
            if (name == legacyAc && value is int ac) legacy.ac = (uint)ac;
            else if (name == legacyDc && value is int dc) legacy.dc = (uint)dc;
            else if (Guid.TryParseExact(name, "D", out var id) && value is long packed)
                backups.Add(id, ((uint)(packed >> 32), (uint)packed));
            else throw new InvalidDataException();
        }
        return backups;
    }

    public void saveBackup(Guid id, lidActions actions)
    {
        using var key = Registry.CurrentUser.CreateSubKey(registryBackupKey);
        key.SetValue(id.ToString(), ((long)actions.ac << 32) | actions.dc, RegistryValueKind.QWord);
    }

    public void removeBackup(Guid id)
    {
        using var key = Registry.CurrentUser.OpenSubKey(registryBackupKey, true) ?? throw new IOException();
        key.DeleteValue(id.ToString(), false);
    }

    public void removeLegacyBackup()
    {
        using var key = Registry.CurrentUser.OpenSubKey(registryBackupKey, true) ?? throw new IOException();
        key.DeleteValue(legacyAc, false);
        key.DeleteValue(legacyDc, false);
    }
}
