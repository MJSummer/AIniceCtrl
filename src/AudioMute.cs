using System.Runtime.InteropServices;

namespace AIniceCtrl;

/// <summary>
/// 通过 Core Audio 直接切换默认播放设备的静音状态。
/// 原脚本靠 GetConsoleWindow() 发 WM_APPCOMMAND，改到 GUI 进程后没有控制台窗口，改用这条路径。
/// </summary>
internal static class AudioMute
{
    private const int eRender = 0;
    private const int eMultimedia = 1;
    private const uint CLSCTX_ALL = 23;

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    private class MMDeviceEnumerator
    {
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, uint clsCtx, IntPtr activationParams,
            [MarshalAs(UnmanagedType.IUnknown)] out object iface);
    }

    [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        [PreserveSig] int RegisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int UnregisterControlChangeNotify(IntPtr notify);
        [PreserveSig] int GetChannelCount(out uint count);
        [PreserveSig] int SetMasterVolumeLevel(float level, ref Guid ctx);
        [PreserveSig] int SetMasterVolumeLevelScalar(float level, ref Guid ctx);
        [PreserveSig] int GetMasterVolumeLevel(out float level);
        [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
        [PreserveSig] int SetChannelVolumeLevel(uint channel, float level, ref Guid ctx);
        [PreserveSig] int SetChannelVolumeLevelScalar(uint channel, float level, ref Guid ctx);
        [PreserveSig] int GetChannelVolumeLevel(uint channel, out float level);
        [PreserveSig] int GetChannelVolumeLevelScalar(uint channel, out float level);
        [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
        [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
    }

    public static bool TryToggle(out bool nowMuted)
    {
        nowMuted = false;
        try
        {
            var enumerator = (IMMDeviceEnumerator)(new MMDeviceEnumerator());

            int hr = enumerator.GetDefaultAudioEndpoint(eRender, eMultimedia, out var device);
            if (hr != 0 || device == null)
            {
                Log.Warn($"CoreAudio GetDefaultAudioEndpoint 失败 hr=0x{hr:X8}");
                return false;
            }

            Guid iid = typeof(IAudioEndpointVolume).GUID;
            hr = device.Activate(ref iid, CLSCTX_ALL, IntPtr.Zero, out object obj);
            if (hr != 0 || obj == null)
            {
                Log.Warn($"CoreAudio Activate 失败 hr=0x{hr:X8}");
                return false;
            }

            var vol = (IAudioEndpointVolume)obj;
            hr = vol.GetMute(out bool muted);
            if (hr != 0)
            {
                Log.Warn($"CoreAudio GetMute 失败 hr=0x{hr:X8}");
                return false;
            }

            Guid ctx = Guid.Empty;
            hr = vol.SetMute(!muted, ref ctx);
            if (hr != 0)
            {
                Log.Warn($"CoreAudio SetMute 失败 hr=0x{hr:X8}");
                return false;
            }

            nowMuted = !muted;
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn("CoreAudio 静音切换异常: " + ex.Message);
            return false;
        }
    }
}