using System.ComponentModel;
using System.Runtime.InteropServices;

namespace VoiceTransmute;

internal sealed class PlaybackKey : IDisposable
{
    public PlaybackKey() => Send(0);
    public void Dispose() => Send(2); // KEYEVENTF_KEYUP

    private static void Send(uint flags)
    {
        var input = new Input { Type = 1 }; // INPUT_KEYBOARD
        input.Data.Keyboard.Key = (ushort)Keys.F13;
        input.Data.Keyboard.Scan = (ushort)MapVirtualKey((uint)Keys.F13, 0);
        input.Data.Keyboard.Flags = flags;
        if (SendInput(1, ref input, Marshal.SizeOf<Input>()) != 1)
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows could not send the F13 playback key.");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input { public uint Type; public InputData Data; }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputData
    {
        [FieldOffset(0)] public KeyboardInput Keyboard;
        [FieldOffset(0)] public MouseInput Mouse; // Determines the native union size.
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput { public ushort Key, Scan; public uint Flags, Time; public nuint ExtraInfo; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput { public int X, Y; public uint Data, Flags, Time; public nuint ExtraInfo; }

    [DllImport("user32", SetLastError = true)]
    private static extern uint SendInput(uint count, ref Input input, int size);

    [DllImport("user32", EntryPoint = "MapVirtualKeyW")]
    private static extern uint MapVirtualKey(uint code, uint mapType);
}
