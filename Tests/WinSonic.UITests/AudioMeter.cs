using System.Runtime.InteropServices;

namespace WinSonic.UITests;

/// <summary>Measures how loud what a program plays is, before the volume of the speakers.</summary>
internal static class AudioMeter
{
    /// <summary>The highest sample of the last moment, from 0 to 1.</summary>
    public static double GetPeak(int processId)
    {
        var devices = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        devices.GetDefaultAudioEndpoint(0, 1, out var device);
        var managerId = typeof(IAudioSessionManager2).GUID;
        device.Activate(ref managerId, 1, IntPtr.Zero, out object manager);
        ((IAudioSessionManager2)manager).GetSessionEnumerator(out var sessions);
        sessions.GetCount(out int count);
        double peak = 0;
        for (int i = 0; i < count; i++)
        {
            sessions.GetSession(i, out object session);
            ((IAudioSessionControl2)session).GetProcessId(out int id);
            if (id == processId)
            {
                ((IAudioMeterInformation)session).GetPeakValue(out float value);
                peak = Math.Max(peak, value);
            }
        }
        return peak;
    }

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumerator;

    // Methods that aren't used only keep their place.
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints();
        void GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        void Activate(ref Guid id, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result);
    }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionManager2
    {
        void GetAudioSessionControl();
        void GetSimpleAudioVolume();
        void GetSessionEnumerator(out IAudioSessionEnumerator sessions);
    }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionEnumerator
    {
        void GetCount(out int count);
        void GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session);
    }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioSessionControl2
    {
        void GetState();
        void GetDisplayName();
        void SetDisplayName();
        void GetIconPath();
        void SetIconPath();
        void GetGroupingParam();
        void SetGroupingParam();
        void RegisterAudioSessionNotification();
        void UnregisterAudioSessionNotification();
        void GetSessionIdentifier();
        void GetSessionInstanceIdentifier();
        void GetProcessId(out int processId);
    }

    [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioMeterInformation
    {
        void GetPeakValue(out float peak);
    }
}
