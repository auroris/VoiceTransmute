using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace VoiceTransmute;

internal sealed class SpeechPrompt : Form
{
    private readonly TextBox input = new() { Dock = DockStyle.Fill, AccessibleName = "Text to speak" };
    private readonly Func<string, bool> submit;
    private readonly bool supportsTags;

    public SpeechPrompt(Func<string, bool> submit, string modelId, string? savedPicks, Action<string> savePicks)
    {
        this.submit = submit;
        Text = "VoiceTransmute · Type to speak";
        Font = SystemFonts.MessageBoxFont;
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.Manual;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        TopMost = true;
        supportsTags = modelId is "eleven_v3" or "eleven_v4" or "eleven_v4_turbo";
        ClientSize = supportsTags ? new Size(620, 405) : new Size(470, 58);
        Padding = new Padding(12);
        var speak = new Button { Text = "Speak", Dock = DockStyle.Right, Width = 76 };
        speak.Click += (_, _) => Submit();
        var entry = new Panel { Dock = DockStyle.Top, Height = 32 };
        entry.Controls.Add(input);
        entry.Controls.Add(speak);
        if (supportsTags)
        {
            var quick = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AccessibleName = "Quick picks" };
            var picks = new List<string>();
            var catalog = new Dictionary<string, string>();
            var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, AccessibleName = "Emotion tags" };
            var groups = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1 };
            groups.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            scroll.Controls.Add(groups);

            void AddTag(FlowLayoutPanel row, string emotion)
            {
                string tag = $"[{emotion}]";
                var button = new Button { Text = tag,
                    AccessibleName = tag,
                    AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(2) };
                button.Click += (_, _) =>
                {
                    input.SelectedText = tag + " ";
                    input.Focus();
                };
                button.MouseUp += (_, e) =>
                {
                    if (e.Button != MouseButtons.Right) return;
                    input.Focus();
                    if (row == quick)
                    {
                        picks.Remove(tag);
                        button.Dispose();
                    }
                    else
                    {
                        if (picks.Contains(tag)) return;
                        picks.Add(tag);
                        AddTag(quick, emotion);
                    }
                    savePicks(string.Join("|", picks));
                };
                if (row != quick) catalog.Add(tag, emotion);
                row.Controls.Add(button);
            }

            void AddGroup(string name, params string[] emotions)
            {
                groups.Controls.Add(new Label { Text = name, AutoSize = true, Margin = new Padding(2, 6, 2, 0) });
                var row = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Margin = Padding.Empty };
                groups.Controls.Add(row);
                foreach (var emotion in emotions) AddTag(row, emotion);
            }

            AddGroup("Upbeat", "happy", "happily", "excited", "playful", "amazed", "powerful", "proud",
                "optimistic", "startled", "hopeful", "triumphant", "mischievous", "mischievously");
            AddGroup("Heated", "angry", "mad", "aggressive", "bitter", "critical", "repelled", "disgusted", "frustrated");
            AddGroup("Tense", "anxious", "stressed", "scared", "threatened", "vulnerable", "confused", "busy",
                "jittery", "puzzled", "frazzled", "nervous");
            AddGroup("Low energy", "sad", "crying", "sorrowful", "tired", "bored", "distant", "despair", "let down");
            AddGroup("Calm and reflective", "peaceful", "content", "curious", "thoughtful", "trusting", "intrigued", "smug");
            foreach (var tag in (savedPicks ?? "[happy]|[sad]|[crying]").Split('|').Distinct())
            {
                if (!catalog.TryGetValue(tag, out var emotion)) continue;
                picks.Add(tag);
                AddTag(quick, emotion);
            }
            Controls.Add(scroll);
            Controls.Add(quick);
            input.TextChanged += (_, _) => ConvertShortcuts();
        }
        Controls.Add(entry);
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

    private void ConvertShortcuts(bool submitting = false)
    {
        var text = input.Text;
        var originalCaret = input.SelectionStart;
        var caret = originalCaret;
        text = Regex.Replace(text, @"(?i)\blol\b", match =>
        {
            const string laugh = "[laugh]";
            if (!submitting && match.Index + match.Length == text.Length) return match.Value;
            if (match.Index < originalCaret) caret += laugh.Length - match.Length;
            return laugh;
        });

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
        if (supportsTags) ConvertShortcuts(submitting: true);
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
