using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace VoiceTransmute;

internal sealed class SpeechPrompt : Form
{
    private readonly TextBox input = new() { Dock = DockStyle.Fill, AccessibleName = "Text to speak" };
    private readonly Func<string, bool> submit;

    public SpeechPrompt(Func<string, bool> submit, string modelId)
    {
        this.submit = submit;
        Text = "VoiceTransmute Â· Type to speak";
        Font = SystemFonts.MessageBoxFont;
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.Manual;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        TopMost = true;
        bool supportsTags = modelId is "eleven_v3" or "eleven_v4" or "eleven_v4_turbo";
        ClientSize = new Size(470, supportsTags ? 94 : 58);
        Padding = new Padding(12);
        var speak = new Button { Text = "Speak", Dock = DockStyle.Right, Width = 76 };
        speak.Click += (_, _) => Submit();
        Controls.Add(input);
        Controls.Add(speak);
        if (supportsTags)
        {
            var tags = new Button { Text = "Emotion tags…", Dock = DockStyle.Bottom, Height = 32 };
            var menu = new ContextMenuStrip();
            tags.Disposed += (_, _) => menu.Dispose();
            void AddGroup(string name, params string[] emotions)
            {
                var group = new ToolStripMenuItem(name);
                menu.Items.Add(group);
                foreach (var emotion in emotions)
                {
                    var tag = $"[{emotion}]";
                    group.DropDownItems.Add(tag, null, (_, _) =>
                    {
                        input.SelectedText = tag + " ";
                        input.Focus();
                    });
                }
            }
            AddGroup("Upbeat", "happy", "happily", "excited", "playful", "amazed", "powerful", "proud",
                "optimistic", "startled", "hopeful", "triumphant", "mischievous", "mischievously");
            AddGroup("Heated", "angry", "mad", "aggressive", "bitter", "critical", "repelled", "disgusted", "frustrated");
            AddGroup("Tense", "anxious", "stressed", "scared", "threatened", "vulnerable", "confused", "busy",
                "jittery", "puzzled", "frazzled", "nervous");
            AddGroup("Low energy", "sad", "crying", "sorrowful", "tired", "bored", "distant", "despair", "let down");
            AddGroup("Calm and reflective", "peaceful", "content", "curious", "thoughtful", "trusting", "intrigued", "smug");
            menu.Items.Add("Custom emotion…", null, (_, _) =>
            {
                input.SelectedText = "[] ";
                input.SelectionStart -= 2;
                input.Focus();
            });
            tags.Click += (_, _) => menu.Show(tags, new Point(0, tags.Height));
            Controls.Add(tags);
            input.TextChanged += (_, _) => ConvertEmoticons();
        }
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

    private void ConvertEmoticons()
    {
        var text = input.Text;
        var caret = input.SelectionStart;
        Match face;
        while ((face = Regex.Match(text, @":(?:\)|'\(|\()")).Success)
        {
            int start = face.Index;
            while (start > 0 && (char.IsWhiteSpace(text[start - 1]) || ".!?".Contains(text[start - 1]))) start--;
            while (start > 0 && !".!?".Contains(text[start - 1])) start--;
            while (start < face.Index && char.IsWhiteSpace(text[start])) start++;

            int remove = face.Index, end = remove + face.Length;
            if (remove > start && text[remove - 1] == ' ' &&
                (end == text.Length || char.IsWhiteSpace(text[end]) || char.IsPunctuation(text[end]))) remove--;
            else if (remove == start && end < text.Length && text[end] == ' ') end++;
            text = text.Remove(remove, end - remove);
            caret -= Math.Clamp(caret - remove, 0, end - remove);
            if (Regex.IsMatch(text[start..], @"^\[[^\]]+\]")) continue;
            var tag = face.Value switch { ":)" => "[happy]", ":(" => "[sad]", _ => "[crying]" };
            var prefix = tag + " ";
            text = text.Insert(start, prefix);
            if (caret >= start) caret += prefix.Length;
        }
        if (text == input.Text) return;
        input.Text = text;
        input.SelectionStart = caret;
    }

    private void Submit()
    {
        var text = input.Text.Trim();
        if (text.Length == 0) { Dismiss(); return; }
        if (submit(text)) Dismiss();
        else Text = "Speech queue is full Â· Try again";
    }

    private void Dismiss()
    {
        Hide();
        input.Clear();
        Text = "VoiceTransmute Â· Type to speak";
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape) { Dismiss(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    [DllImport("user32")] private static extern bool SetForegroundWindow(nint window);
}
