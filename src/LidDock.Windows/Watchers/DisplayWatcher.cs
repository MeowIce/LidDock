using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using LidDock.Core.Contracts;
using LidDock.Core.Models;
using LidDock.Windows.Native;

namespace LidDock.Windows.Watchers;

public class displayWatcher : iDisplayWatcher, IDisposable
{
    private readonly Func<IReadOnlyList<physicalDisplayInfo>?> query;
    private readonly Func<Task> retryDelay;
    private readonly object notificationLock = new();
    private int generation;
    private bool disposed;

    public event Action<IReadOnlyList<physicalDisplayInfo>>? onDisplaysChanged;
    public bool detectionFailed { get; private set; }

    public displayWatcher() : this(queryNativeDisplays, static () => Task.Delay(150))
    {
    }

    internal displayWatcher(Func<IReadOnlyList<physicalDisplayInfo>?> query, Func<Task> retryDelay)
    {
        this.query = query;
        this.retryDelay = retryDelay;
    }

    public IReadOnlyList<physicalDisplayInfo> queryConnectedDisplays() => query() ?? [];

    public void notifyDisplayConfigurationChanged() => _ = refreshDisplaysAsync();

    internal async Task refreshDisplaysAsync()
    {
        int change;
        lock (notificationLock)
        {
            if (disposed)
            {
                return;
            }
            change = ++generation;
        }

        var displays = query();
        for (var retry = 0; displays == null && retry < 2; retry++)
        {
            await retryDelay().ConfigureAwait(false);
            lock (notificationLock)
            {
                if (change != generation)
                {
                    return;
                }
            }
            displays = query();
        }

        lock (notificationLock)
        {
            if (change != generation)
            {
                return;
            }
            detectionFailed = displays == null;
            onDisplaysChanged?.Invoke(displays ?? []);
        }
    }

    private static IReadOnlyList<physicalDisplayInfo>? queryNativeDisplays()
    {
        try
        {
            for (var attempt = 0; attempt < 3; attempt++)
            {
                var sizeResult = nativeMethods.getDisplayConfigBufferSizes(
                    nativeConstants.qdcOnlyActivePaths,
                    out var pathCount,
                    out var modeCount);

                if (sizeResult == nativeConstants.errorInsufficientBuffer)
                {
                    continue;
                }
                if (sizeResult != nativeConstants.errorSuccess)
                {
                    return null;
                }
                if (pathCount == 0)
                {
                    return [];
                }

                var paths = new displayConfigPathInfo[pathCount];
                var modes = new displayConfigModeInfo[modeCount];
                var queryResult = nativeMethods.queryDisplayConfig(
                    nativeConstants.qdcOnlyActivePaths,
                    ref pathCount,
                    paths,
                    ref modeCount,
                    modes,
                    IntPtr.Zero);

                if (queryResult == nativeConstants.errorInsufficientBuffer)
                {
                    continue;
                }
                if (queryResult != nativeConstants.errorSuccess)
                {
                    return null;
                }

                var displays = new physicalDisplayInfo[pathCount];
                for (var i = 0; i < pathCount; i++)
                {
                    var target = paths[i].targetInfo;
                    var deviceName = new displayConfigTargetDeviceName
                    {
                        type = displayConfigDeviceInfoType.getTargetName,
                        size = (uint)Marshal.SizeOf<displayConfigTargetDeviceName>(),
                        adapterId = target.adapterId,
                        id = target.id
                    };

                    if (nativeMethods.displayConfigGetDeviceInfo(ref deviceName) != nativeConstants.errorSuccess)
                    {
                        return null;
                    }
                    displays[i] = createDisplay(target.outputTechnology, deviceName.monitorFriendlyDeviceName, deviceName.monitorDevicePath);
                }
                return displays;
            }
        }
        catch (Exception error) when (error is ExternalException or TypeLoadException or MarshalDirectiveException)
        {
            return null;
        }

        return null;
    }

    internal static physicalDisplayInfo createDisplay(displayTechnology technology, string? friendlyName, string? devicePath)
    {
        var isInternal = technology is displayTechnology.internalDisplay or displayTechnology.lvds
            or displayTechnology.displayPortEmbedded or displayTechnology.udiEmbedded;
        devicePath ??= string.Empty;
        var isVirtual = technology == displayTechnology.indirectVirtual ||
                        devicePath.Contains("ROOT#RDP", StringComparison.OrdinalIgnoreCase) ||
                        devicePath.Contains("IddCx", StringComparison.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(friendlyName))
        {
            friendlyName = isInternal ? "Internal Display" : "External Monitor";
        }
        return new physicalDisplayInfo(friendlyName, technology, isInternal, isVirtual, devicePath);
    }

    void IDisposable.Dispose() => dispose();

    public void dispose()
    {
        lock (notificationLock)
        {
            disposed = true;
            generation++;
            onDisplaysChanged = null;
        }
    }
}
