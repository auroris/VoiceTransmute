using System.Runtime.InteropServices;

namespace VoiceTransmute;

internal sealed class SpeechPrompt : Form
{
    private readonly TextBox input = new() { Dock = DockStyle.Fill, AccessibleName = "Text to speak" };
    private readonly Func<string, bool> submit;

    public SpeechPrompt(Func<string, bool> submit)
    {
        this.submit = submit;
        Text = "VoiceTransmute · Type to speak";
        Font = SystemFonts.MessageBoxFont;
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.Manual;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        TopMost = true;
        ClientSize = new Size(470, 58);
        Padding = new Padding(12);
        var speak = new Button { Text = "Speak", Dock = DockStyle.Right, Width = 76 };
        speak.Click += (_, _) => Submit();
        Controls.Add(input);
        Controls.Add(speak);
        AcceptButton = speak;
        FormClosing += (_, e) =>
        {
            if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Dismiss(); }
        };
    }

    public void OpenPrompt()
    {
        if (!Visible)
        {
            var area = Screen.FromPoint(Cursor.Position).WorkingArea;
            Location = new Point(area.Left + (area.Width - Width) / 2, area.Top + (area.Height - Height) / 2);
            Show();
        }
        SetForegroundWindow(Handle);
        Activate();
        input.Focus();
    }

    private void Submit()
    {
        var text = input.Text.Trim();
        if (text.Length == 0) { Dismiss(); return; }
        if (submit(text)) Dismiss();
        else Text = "Speech queue is full · Try again";
    }

    private void Dismiss()
    {
        Hide();
        input.Clear();
        Text = "VoiceTransmute · Type to speak";
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape) { Dismiss(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    [DllImport("user32")] private static extern bool SetForegroundWindow(nint window);
}
