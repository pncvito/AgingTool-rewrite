using System.Runtime.InteropServices;

namespace AgingTool.App.Services;

/// <summary>Reads system idle time through <c>GetLastInputInfo</c>.</summary>
public sealed class Win32IdleTimeSource : IIdleTimeSource
{
    public TimeSpan GetIdleTime()
    {
        if (!OperatingSystem.IsWindows())
        {
            return TimeSpan.Zero;
        }

        var info = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        if (!GetLastInputInfo(ref info))
        {
            return TimeSpan.Zero;
        }

        var idleMs = unchecked(Environment.TickCount - (int)info.Time);
        if (idleMs < 0)
        {
            idleMs = 0;
        }

        return TimeSpan.FromMilliseconds(idleMs);
    }

    [DllImport("user32.dll")]
    private static extern bool GetLastInputInfo(ref LastInputInfo plii);

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint Size;
        public uint Time;
    }
}
