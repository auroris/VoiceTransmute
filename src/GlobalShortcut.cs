using System.ComponentModel;
using System.Runtime.InteropServices;

namespace VoiceTransmute;

internal readonly record struct Binding(Keys Key, uint Modifiers, int MouseButton)
{
    public const string NoKeybinding = "No keybinding";

    public static Binding Parse(string text)
    {
        if (string.IsNullOrWhiteSpace(text) || text.Equals(NoKeybinding, StringComparison.OrdinalIgnoreCase) ||
            text.Equals("off", StringComparison.OrdinalIgnoreCase)) return default;
        int mouse = text.Replace(" ", "").ToUpperInvariant() switch
        {
            "MOUSE4" or "MOUSEBUTTON4" or "XBUTTON1" => 1,
            "MOUSE5" or "MOUSEBUTTON5" or "XBUTTON2" => 2,
            _ => 0
        };
        if (mouse != 0) return new(Keys.None, 0, mouse);

        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        uint modifiers = 0;
        foreach (var modifier in parts[..^1])
            modifiers |= modifier.ToUpperInvariant() switch
            {
                "ALT" => 1u, "CTRL" or "CONTROL" => 2u, "SHIFT" => 4u, "WIN" => 8u,
                _ => throw new ArgumentException($"Unknown shortcut modifier '{modifier}'.")
            };
        if (!Enum.TryParse<Keys>(parts[^1], true, out var key) || !Enum.IsDefined(key) ||
            key is <= Keys.None or > (Keys)254 or Keys.ShiftKey or Keys.Menu or Keys.ControlKey ||
            (modifiers == 0 && key is Keys.Enter or Keys.Escape))
            throw new ArgumentException($"Invalid shortcut '{text}'. Try Shift+Enter, F8, Mouse5, or off.");
        return new(key, modifiers, 0);
    }
}

internal sealed class GlobalShortcut : NativeWindow, IDisposable
{
    private const int HotkeyMessage = 0x0312, MouseDownMessage = 0x8001, MouseUpMessage = 0x8002;
    private readonly MouseProc mouseProc;
    private readonly Binding binding;
    private readonly Action down;
    private readonly Action? up;
    private readonly System.Windows.Forms.Timer release = new() { Interval = 15 };
    private nint hook;
    private bool held;

    public GlobalShortcut(Binding binding, Action down, Action? up = null)
    {
        this.binding = binding;
        this.down = down;
        this.up = up;
        mouseProc = OnMouse;
        if (binding == default) return;
        CreateHandle(new CreateParams { Parent = -3 }); // HWND_MESSAGE
        if (binding.MouseButton != 0)
        {
            hook = SetWindowsHookEx(14, mouseProc, GetModuleHandle(null), 0);
            if (hook != 0) return;
        }
        else if (RegisterHotKey(Handle, 1, binding.Modifiers | 0x4000, (uint)binding.Key))
        {
            release.Tick += (_, _) =>
            {
                if (GetAsyncKeyState((int)binding.Key) >= 0 ||
                    ((binding.Modifiers & 1) != 0 && GetAsyncKeyState((int)Keys.Menu) >= 0) ||
                    ((binding.Modifiers & 2) != 0 && GetAsyncKeyState((int)Keys.ControlKey) >= 0) ||
                    ((binding.Modifiers & 4) != 0 && GetAsyncKeyState((int)Keys.ShiftKey) >= 0) ||
                    ((binding.Modifiers & 8) != 0 && GetAsyncKeyState((int)Keys.LWin) >= 0 && GetAsyncKeyState((int)Keys.RWin) >= 0))
                    Released();
            };
            return;
        }
        var error = new Win32Exception(Marshal.GetLastWin32Error());
        Dispose();
        throw new InvalidOperationException($"Couldn't register the shortcut. {error.Message} Choose another binding.");
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == HotkeyMessage || m.Msg == MouseDownMessage)
        {
            if (held && m.Msg == HotkeyMessage) Released(); // MOD_NOREPEAT implies a fresh physical press.
            if (held) return;
            held = up != null;
            down();
            if (held && binding.MouseButton == 0) release.Start();
        }
        else if (m.Msg == MouseUpMessage) Released();
        else base.WndProc(ref m);
    }

    private void Released()
    {
        release.Stop();
        if (!held) return;
        held = false;
        up?.Invoke();
    }

    private nint OnMouse(int code, nint message, nint data)
    {
        // The high word of MSLLHOOKSTRUCT.mouseData identifies the side button.
        if (code >= 0 && (message == 0x020B || message == 0x020C) &&
            (Marshal.ReadInt32(data, 8) >> 16) == binding.MouseButton)
        {
            PostMessage(Handle, message == 0x020B ? MouseDownMessage : MouseUpMessage, 0, 0);
            return 1;
        }
        return CallNextHookEx(0, code, message, data);
    }

    public void Dispose()
    {
        release.Dispose();
        if (hook != 0) { UnhookWindowsHookEx(hook); hook = 0; }
        if (Handle == 0) return;
        if (binding.MouseButton == 0) UnregisterHotKey(Handle, 1);
        DestroyHandle();
    }

    private delegate nint MouseProc(int code, nint message, nint data);
    [DllImport("user32", SetLastError = true)] private static extern bool RegisterHotKey(nint window, int id, uint mods, uint key);
    [DllImport("user32")] private static extern bool UnregisterHotKey(nint window, int id);
    [DllImport("user32", SetLastError = true)] private static extern nint SetWindowsHookEx(int id, MouseProc proc, nint module, uint thread);
    [DllImport("user32")] private static extern bool UnhookWindowsHookEx(nint hook);
    [DllImport("user32")] private static extern nint CallNextHookEx(nint hook, int code, nint message, nint data);
    [DllImport("user32")] private static extern bool PostMessage(nint window, int msg, nint wParam, nint lParam);
    [DllImport("user32")] private static extern short GetAsyncKeyState(int key);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] private static extern nint GetModuleHandle(string? name);
}
