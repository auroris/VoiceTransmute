namespace VoiceTransmute;

internal sealed class VoiceSettingsDialog : Form
{
    // Null means the next request should use the voice's settings on ElevenLabs.
    public TtsSettings? Values { get; private set; }

    public VoiceSettingsDialog(string voiceName, string modelName, string modelId, TtsSettings? current)
    {
        Text = "Voice settings";
        Font = new Font("Segoe UI", 10);
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        BackColor = Color.FromArgb(242, 245, 247);

        var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, MinimumSize = new Size(460, 0), Padding = new Padding(18) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        Controls.Add(layout);
        var bold = new Font(Font, FontStyle.Bold);
        int row = 0;
        void AddRow(Control control)
        {
            layout.Controls.Add(control, 0, row++);
            layout.SetColumnSpan(control, 2);
        }
        void Note(string text) => AddRow(new Label { Text = text, AutoSize = true, MaximumSize = new Size(460, 0),
            ForeColor = Color.FromArgb(69, 86, 98), Margin = new Padding(3, 0, 3, 12) });
        TrackBar Slider(string name, int value)
        {
            var slider = new TrackBar { AccessibleName = name, Minimum = 0, Maximum = 100, Value = value,
                TickStyle = TickStyle.None, Dock = DockStyle.Fill, AutoSize = false, Height = 30, Margin = Padding.Empty };
            var percent = new Label { Text = $"{value}%", AutoSize = true, Anchor = AnchorStyles.Right };
            slider.ValueChanged += (_, _) => percent.Text = $"{slider.Value}%";
            layout.Controls.Add(new Label { Text = name, AutoSize = true, Font = bold }, 0, row);
            layout.Controls.Add(percent, 1, row++);
            AddRow(slider);
            return slider;
        }

        AddRow(new Label { Text = $"{voiceName}  ·  {modelName}", UseMnemonic = false, AutoSize = true,
            MaximumSize = new Size(460, 0), Font = new Font(Font.FontFamily, 13, FontStyle.Bold),
            ForeColor = Color.FromArgb(24, 45, 62) });
        Note(current == null ? "Save to override ElevenLabs defaults for new typed speech."
            : "Saved locally for new typed speech with this voice and model.");

        var save = new Button { Text = "Save", AutoSize = true, DialogResult = DialogResult.OK };
        if (TtsSettings.UsesPresets(modelId))
        {
            AddRow(new Label { Text = "Stability", Font = bold, AutoSize = true });
            var preset = new ComboBox { AccessibleName = "Stability", DropDownStyle = ComboBoxStyle.DropDownList,
                Dock = DockStyle.Fill };
            foreach (var option in Enum.GetValues<StabilityPreset>()) preset.Items.Add(option);
            AddRow(preset);
            preset.SelectedItem = current == null ? StabilityPreset.Natural : (StabilityPreset)current.Stability;
            Note("Eleven v3 uses stability presets and has no similarity control.");
            save.Click += (_, _) => Values = new((int)(StabilityPreset)preset.SelectedItem!, null);
        }
        else
        {
            var similarity = Slider("Similarity", current?.Similarity ?? 75);
            Note("Higher values follow the original voice more closely.");
            var stability = Slider("Stability", current?.Stability ?? 50);
            Note("Lower values add expression. Higher values steady the delivery.");
            save.Click += (_, _) => Values = new(stability.Value, similarity.Value);
        }

        var reset = new Button { Text = "Use ElevenLabs defaults", AutoSize = true,
            Enabled = current != null, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false, Margin = Padding.Empty };
        buttons.Controls.AddRange([cancel, save]);
        layout.Controls.Add(reset, 0, row);
        layout.Controls.Add(buttons, 1, row);
        AcceptButton = save;
        CancelButton = cancel;
    }
}
