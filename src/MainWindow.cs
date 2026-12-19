namespace VoiceTransmute;

internal sealed class MainWindow : Form
{
    private readonly HttpClient http;
    private readonly Settings settings;
    private Dictionary<string, string> prefs => settings.Preferences;
    private readonly CancellationTokenSource closing = new();
    private readonly CreditMeter credits;
    private readonly Button apiKey = new() { Text = "API key…", AutoSize = true, Anchor = AnchorStyles.Right };
    private readonly Button voiceSettings = new() { Text = "Voice settings…", AutoSize = true };
    private readonly ComboBox voice = Picker(), model = Picker(), tts = Picker(), shortcut = Picker();
    private readonly ComboBox input = Picker(), output = Picker();
    private readonly ComboBox mode = Picker(), micShortcut = Picker();
    private readonly TextBox folder = new() { Dock = DockStyle.Fill };
    private readonly CheckBox noise = new() { AutoSize = true, Text = "Remove background noise" };
    private readonly Button start = new() { Text = "Start session", AutoSize = true };
    private readonly Button mute = new() { Text = "Mute mic", AutoSize = true };
    private readonly Button type = new() { Text = "Type to speak", AutoSize = true };
    private readonly Button file = new() { Text = "Convert file…", AutoSize = true };
    private readonly CheckBox playbackPtt = new() { Text = "Hold F13 during playback", AutoSize = true };
    private readonly Button sendF13 = new() { Text = "Send F13 in 3 seconds", AutoSize = true };
    private Task setupKeyTask = Task.CompletedTask;
    private readonly Button browse = new() { Text = "Browse…", AutoSize = true };
    private readonly LinkLabel reload = new() { Text = "Refresh voices and models", AutoSize = true };
    private readonly Label state = new() { Text = "Idle", AutoSize = true, ForeColor = Color.Teal };
    private readonly TextBox status = new() { ReadOnly = true, Multiline = true, Dock = DockStyle.Fill,
        BorderStyle = BorderStyle.None, ScrollBars = ScrollBars.Vertical, TabStop = false, AccessibleName = "Activity" };
    private LiveSession? session;
    private SpeechPrompt? prompt;
    private CancellationTokenSource? listening;
    private Task sessionTask = Task.CompletedTask, fileTask = Task.CompletedTask, catalogTask = Task.CompletedTask;
    private bool canClose;
    private enum MicMode { Open, Ptt, Off }
    private MicMode CurrentMode => (MicMode)mode.SelectedIndex;
    private bool PushToTalk => CurrentMode == MicMode.Ptt;
    private bool MicEnabled => CurrentMode != MicMode.Off && !AudioDevice.Off.Equals(input.SelectedItem);

    public MainWindow(HttpClient http, Settings settings, Dictionary<string, string> options)
    {
        this.http = http;
        this.settings = settings;
        credits = new CreditMeter(http, closing.Token);
        Text = "VoiceTransmute";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Font = new Font("Segoe UI", 10);
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Color.FromArgb(242, 245, 247);
        ClientSize = new Size(744, 650);
        MinimumSize = new Size(645, 610);
        AutoScroll = true;
        StartPosition = FormStartPosition.CenterScreen;
        BuildLayout();

        var voiceId = options.GetValueOrDefault("--voice") ?? prefs.GetValueOrDefault("voice_id") ?? Program.DefaultVoice.Id;
        var savedName = prefs.GetValueOrDefault("voice_id") == voiceId ? prefs.GetValueOrDefault("voice_name") : null;
        var initialVoice = voiceId == Program.DefaultVoice.Id ? Program.DefaultVoice : new Choice(voiceId, voiceId);
        voice.Items.Add(string.IsNullOrWhiteSpace(savedName) ? initialVoice : new Choice(voiceId, savedName));
        voice.SelectedIndex = 0;
        SelectValue(model, options.GetValueOrDefault("--model") ?? prefs.GetValueOrDefault("model_id") ?? Program.DefaultModel);
        SelectValue(tts, prefs.GetValueOrDefault("tts_model") ?? Program.DefaultTtsModel);
        shortcut.Items.AddRange(["Shift+Enter", "Ctrl+Alt+Space", "F8", "Mouse4", "Mouse5", "off"]);
        SelectValue(shortcut, options.GetValueOrDefault("--hotkey") ?? prefs.GetValueOrDefault("tts_hotkey") ?? "Shift+Enter");
        mode.Items.AddRange(["Open mic with mute", "Push to talk", "Off"]);
        mode.SelectedIndex = (int)(prefs.GetValueOrDefault("mic_mode") switch
        {
            "ptt" => MicMode.Ptt, "off" => MicMode.Off, _ => MicMode.Open
        });
        micShortcut.Items.AddRange([Binding.NoKeybinding, "Mouse4", "Mouse5", "F8", "F9", "Ctrl+Alt+V"]);
        void LoadMicShortcut()
        {
            var saved = CurrentMode switch
            {
                MicMode.Ptt => prefs.GetValueOrDefault("ptt_hotkey") ?? "Mouse4",
                MicMode.Open => prefs.GetValueOrDefault("mute_hotkey"),
                _ => null
            };
            SelectValue(micShortcut, string.IsNullOrWhiteSpace(saved) || saved.Equals("off", StringComparison.OrdinalIgnoreCase)
                ? Binding.NoKeybinding : saved);
        }
        LoadMicShortcut();
        var previousMode = CurrentMode;
        mode.SelectedIndexChanged += (_, _) =>
        {
            SaveMicShortcut(previousMode);
            previousMode = CurrentMode;
            LoadMicShortcut();
            ToggleControls(false);
        };
        folder.Text = settings.RecordingDirectory;
        noise.Checked = settings.RemoveNoise;
        playbackPtt.Checked = bool.TryParse(prefs.GetValueOrDefault("playback_ptt"), out bool enabled) && enabled;
        sendF13.Click += (_, _) => setupKeyTask = SendSetupKeyAsync();
        SetUpDevices(input, true, options.GetValueOrDefault("--input"), "input_device");
        SetUpDevices(output, false, options.GetValueOrDefault("--output"), "output_device");

        start.Click += (_, _) =>
        {
            if (listening == null) sessionTask = RunSessionAsync();
            else
            {
                start.Enabled = type.Enabled = mute.Enabled = false;
                state.Text = "Stopping";
                listening.Cancel();
            }
        };
        mute.Click += (_, _) => { if (!PushToTalk) ToggleMute(); };
        mute.MouseDown += (_, e) => { if (PushToTalk && e.Button == MouseButtons.Left) Talk(true); };
        mute.MouseUp += (_, _) => { if (PushToTalk) Talk(false); };
        mute.MouseCaptureChanged += (_, _) => { if (PushToTalk && !mute.Capture) Talk(false); };
        type.Click += (_, _) => prompt?.OpenPrompt();
        voice.SelectionChangeCommitted += (_, _) => { if (voice.SelectedItem is Choice c) session?.SetVoice(c.Id); };
        file.Click += (_, _) => fileTask = ConvertFileAsync();
        browse.Click += (_, _) =>
        {
            using var dialog = new FolderBrowserDialog { InitialDirectory = folder.Text, Description = "Save sent and received recordings" };
            if (dialog.ShowDialog(this) == DialogResult.OK) folder.Text = dialog.SelectedPath;
        };
        apiKey.Click += async (_, _) => await EditApiKeyAsync();
        voiceSettings.Click += (_, _) => EditVoiceSettings();
        tts.DropDown += (_, _) => tts.DropDownWidth = tts.Width + voiceSettings.Width;
        reload.LinkClicked += (_, _) => catalogTask = RefreshAsync();
        Shown += (_, _) =>
        {
            credits.RefreshBalance();
            if (settings.ApiKey != null) catalogTask = RefreshAsync();
            else if (settings.HasSavedKey) Report("Windows couldn't read the saved API key. Select API key… to replace it.");
        };
        FormClosing += CloseAsync;
        ToggleControls(false);
    }

    private static ComboBox Picker()
    {
        var box = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList,
            IntegralHeight = false, DropDownHeight = 260 };
        box.KeyPress += (_, e) => e.Handled = !char.IsControl(e.KeyChar);
        return box;
    }

    private static void SelectValue(ComboBox box, string value)
    {
        if (!box.Items.Contains(value)) box.Items.Add(value);
        box.SelectedItem = value;
    }

    private void BuildLayout()
    {
        var root = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Padding = new Padding(24, 16, 24, 14), RowCount = 5, ColumnCount = 1 };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int row = 0; row < root.RowCount; row++) root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Controls.Add(root);
        var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, AutoSize = true, Padding = new Padding(0, 0, 0, 8) };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.Controls.Add(new Label { Text = "VoiceTransmute", AutoSize = true, Font = new Font(Font.FontFamily, 21, FontStyle.Bold),
            ForeColor = Color.FromArgb(24, 45, 62) }, 0, 0);
        state.Anchor = AnchorStyles.Right;
        state.TextAlign = ContentAlignment.MiddleRight;
        state.Padding = new Padding(0, 10, 4, 0);
        header.Controls.Add(state, 1, 0);
        header.Controls.Add(apiKey, 2, 0);
        root.Controls.Add(header, 0, 0);
        root.Controls.Add(credits, 0, 1);

        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(14, 10, 14, 10),
            AutoSize = true, ColumnCount = 2, RowCount = 7 };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        root.Controls.Add(grid, 0, 2);
        void Field(string label, Control control, int x, int y, int span = 1, Control? action = null)
        {
            var group = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, RowCount = 2, Margin = new Padding(6, 3, 6, 5) };
            group.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            group.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            group.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new Padding(0, 0, 0, 4) }, 0, 0);
            control.AccessibleName = label;
            group.Controls.Add(control, 0, 1);
            if (action == reload) { group.Controls.Add(action, 1, 0); group.SetColumnSpan(control, 2); }
            else if (action != null) group.Controls.Add(action, 1, 1);
            else group.SetColumnSpan(control, 2);
            grid.Controls.Add(group, x, y);
            grid.SetColumnSpan(group, span);
        }
        Field("Voice", voice, 0, 0, 2, reload);
        Field("Microphone", input, 0, 1);
        Field("Playback device", output, 1, 1);
        Field("Voice changer model", model, 0, 2);
        Field("Text-to-speech model", tts, 1, 2, action: voiceSettings);
        Field("Microphone mode", mode, 0, 3);
        Field("Mute / push-to-talk shortcut", micShortcut, 1, 3);
        Field("Type-to-speak shortcut", shortcut, 0, 4);
        Field("Microphone processing", noise, 1, 4);
        Field("Recordings folder", folder, 0, 5, 2, browse);

        Field("External push-to-talk", playbackPtt, 0, 6, 2, sendF13);

        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Padding = new Padding(0, 8, 0, 6) };
        foreach (var button in new[] { start, mute, type, file })
        {
            button.Padding = new Padding(7, 2, 7, 2);
            actions.Controls.Add(button);
        }
        start.BackColor = Color.FromArgb(24, 83, 108);
        start.ForeColor = Color.White;
        start.FlatStyle = FlatStyle.Flat;
        root.Controls.Add(actions, 0, 3);
        status.BackColor = BackColor;
        status.Height = Font.Height * 2 + 4;
        status.Dock = DockStyle.Top;
        root.Controls.Add(status, 0, 4);
        Load += (_, _) =>
        {
            int frameHeight = Height - ClientSize.Height;
            int available = Screen.FromControl(this).WorkingArea.Height - frameHeight - 16;
            ClientSize = new Size(ClientSize.Width, Math.Min(available, root.GetPreferredSize(new Size(ClientSize.Width, 0)).Height));
        };
    }

    private void SetUpDevices(ComboBox box, bool isInput, string? index, string preference)
    {
        box.Items.Add(AudioDevice.Selection(isInput, index, prefs.GetValueOrDefault(preference), prefs.GetValueOrDefault(preference + "_id")));
        box.SelectedIndex = 0;
        box.DropDown += (_, _) => RefreshDevices(box, isInput);
    }

    private static AudioDevice? RefreshDevices(ComboBox box, bool isInput)
    {
        var selected = (AudioDevice)box.SelectedItem!;
        var devices = AudioDevice.List(isInput);
        var match = selected.Find(devices);
        if (match == null) devices.Insert(0, selected);
        box.BeginUpdate();
        box.Items.Clear();
        box.Items.AddRange(devices.ToArray());
        box.SelectedItem = match ?? selected;
        box.EndUpdate();
        return match;
    }

    private static string Id(ComboBox box) =>
        box.SelectedItem is Choice choice && box.Text == choice.Name ? choice.Id : box.Text.Trim();

    private static void FillChoices(ComboBox box, List<Choice> choices)
    {
        var id = Id(box);
        if (id.Length > 0 && choices.All(c => c.Id != id))
            choices.Insert(0, box.SelectedItem is Choice selected && selected.Id == id ? selected : new(id, id));
        box.Items.Clear();
        box.Items.AddRange(choices.ToArray());
        box.SelectedItem = choices.Find(c => c.Id == id) ?? choices.FirstOrDefault();
    }

    private async Task LookupVoiceAsync(string id)
    {
        if (id.Length == 0 || !http.DefaultRequestHeaders.Contains("xi-api-key")) return;
        var token = closing.Token;
        try
        {
            var resolved = await ElevenLabs.VoiceAsync(http, id, token);
            if (token.IsCancellationRequested || Id(voice) != id || resolved.Id != id || resolved.Name == id) return;
            var existing = voice.Items.OfType<Choice>().FirstOrDefault(c => c.Id == id);
            if (existing != null) voice.Items.Remove(existing);
            voice.Items.Insert(0, resolved);
            voice.SelectedItem = resolved;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception e)
        {
            if (!token.IsCancellationRequested && Id(voice) == id) Report($"Couldn't look up the voice name. {e.Message}");
        }
    }

    private async Task RefreshAsync()
    {
        if (!HasKey()) return;
        reload.Enabled = false;
        try
        {
            await Task.WhenAll(LoadVoices(), LoadModels());
        }
        finally { reload.Enabled = listening == null && !closing.IsCancellationRequested; }

        async Task LoadVoices()
        {
            try
            {
                var choices = await ElevenLabs.VoicesAsync(http, closing.Token);
                var id = Id(voice);
                bool listedByName = choices.Any(c => c.Id == id && c.Name != id);
                if (!listedByName) choices.RemoveAll(c => c.Id == id);
                FillChoices(voice, choices);
                if (listedByName) return;
            }
            catch (OperationCanceledException) { return; }
            catch (Exception e) when (!closing.IsCancellationRequested) { Report($"Voice list unavailable. Enter a voice ID. {e.Message}"); }
            await LookupVoiceAsync(Id(voice));
        }
        async Task LoadModels()
        {
            try
            {
                var choices = await ElevenLabs.ModelsAsync(http, closing.Token);
                FillChoices(model, choices.Conversion);
                FillChoices(tts, choices.Tts);
            }
            catch (Exception e) when (!closing.IsCancellationRequested) { Report($"Model list unavailable. Enter a model ID. {e.Message}"); }
        }
    }

    private void Report(string message)
    {
        if (closing.IsCancellationRequested) return;
        status.Text = message;
    }

    private bool HasKey()
    {
        if (http.DefaultRequestHeaders.Contains("xi-api-key")) return true;
        Report("Select API key… to enter your ElevenLabs key.");
        return false;
    }

    private void EditVoiceSettings()
    {
        var voiceId = Id(voice);
        var modelId = Id(tts);
        if (voiceId.Length == 0 || modelId.Length == 0)
        {
            Report("Choose a voice and text-to-speech model first.");
            return;
        }
        using var dialog = new VoiceSettingsDialog(voice.Text, tts.Text, modelId, settings.GetTtsSettings(voiceId, modelId));
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try { settings.SaveTtsSettings(voiceId, modelId, dialog.Values); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Report($"Couldn't save voice settings. {error.Message}");
        }
    }

    private async Task EditApiKeyAsync()
    {
        using var dialog = new ApiKeyDialog(settings, http);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        // Sessions and conversions lock the key button. Finish any account reads before changing headers.
        Enabled = false;
        try
        {
            http.CancelPendingRequests();
            await Task.WhenAll(catalogTask, credits.Pending).ConfigureAwait(
                ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
            if (closing.IsCancellationRequested) return;
            ElevenLabs.SetApiKey(http, settings.ApiKey);
            FillChoices(voice, []);
            FillChoices(model, []);
            FillChoices(tts, []);
            Report(settings.HasSavedKey ? "API key saved." : "Saved API key removed.");
            credits.ResetBalance();
            if (settings.ApiKey != null) catalogTask = RefreshAsync();
        }
        finally { if (!closing.IsCancellationRequested) Enabled = true; }
    }

    private void SaveMicShortcut(MicMode micMode)
    {
        if (micMode == MicMode.Off) return;
        var value = micShortcut.Text.Trim();
        prefs[micMode == MicMode.Ptt ? "ptt_hotkey" : "mute_hotkey"] =
            value.Length == 0 || value == Binding.NoKeybinding ? "off" : value;
    }

    private void Save()
    {
        prefs["voice_id"] = Id(voice);
        if (voice.SelectedItem is Choice selected && selected.Id == prefs["voice_id"] && selected.Name != selected.Id)
            prefs["voice_name"] = selected.Name;
        else
            prefs.Remove("voice_name");
        prefs["model_id"] = Id(model);
        prefs["playback_ptt"] = playbackPtt.Checked.ToString();
        prefs["tts_model"] = Id(tts);
        prefs["tts_hotkey"] = shortcut.Text.Trim();
        prefs["mic_mode"] = CurrentMode.ToString().ToLowerInvariant();
        SaveMicShortcut(CurrentMode);
        prefs["recordings_dir"] = Path.GetFullPath(folder.Text.Trim());
        SaveDevice(input, "input_device");
        SaveDevice(output, "output_device");
        prefs["remove_noise"] = noise.Checked.ToString();
        settings.SavePreferences();

        void SaveDevice(ComboBox box, string preference)
        {
            if (box.SelectedItem is not AudioDevice { Name: not null } device) return;
            prefs[preference] = device.Name;
            if (device.EndpointId != null) prefs[preference + "_id"] = device.EndpointId;
            else prefs.Remove(preference + "_id");
        }
    }

    private ElevenLabs Client()
    {
        if (Id(voice).Length == 0 || Id(model).Length == 0 || string.IsNullOrWhiteSpace(folder.Text))
            throw new ArgumentException("Choose a voice, a voice changer model, and a recordings folder.");
        var path = Path.GetFullPath(folder.Text.Trim());
        Directory.CreateDirectory(path);
        return new ElevenLabs(http, Id(model), noise.Checked, path, () => BeginInvoke(credits.RefreshBalance));
    }

    private async Task RunSessionAsync()
    {
        if (!HasKey()) return;
        try
        {
            var device = RefreshDevices(output, false) ??
                throw new InvalidOperationException($"Playback device '{output.Text}' is unavailable. Choose a playback device.");
            AudioDevice? mic = null;
            if (MicEnabled)
                mic = RefreshDevices(input, true) ??
                    throw new InvalidOperationException($"Microphone '{input.Text}' is unavailable. Choose another microphone or Off.");
            if (Id(tts).Length == 0) throw new ArgumentException("Choose a text-to-speech model.");
            var progress = new Progress<string>(Report);
            var live = new LiveSession(Client(), settings, Id(voice), Id(tts), mic, device, PushToTalk, playbackPtt.Checked, ((IProgress<string>)progress).Report);
            session = live;
            prompt = new SpeechPrompt(live.Speak, Id(tts), prefs.GetValueOrDefault("tts_quick_picks"), picks =>
            {
                prefs["tts_quick_picks"] = picks;
                try { settings.SavePreferences(); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    Report($"Couldn't save quick picks. {e.Message}");
                }
            });
            var typing = CurrentMode == MicMode.Off ? default : Binding.Parse(shortcut.Text.Trim());
            var micBinding = mic != null ? Binding.Parse(micShortcut.Text.Trim()) : default;
            if (playbackPtt.Checked && (typing.Key == Keys.F13 || micBinding.Key == Keys.F13))
                throw new ArgumentException("Choose a different VoiceTransmute shortcut so F13 can control playback push-to-talk.");
            if (typing != default && typing == micBinding)
                throw new ArgumentException("Choose different shortcuts for the microphone and typed speech.");
            using var typeBinding = new GlobalShortcut(typing, prompt.OpenPrompt);
            using var microphoneBinding = new GlobalShortcut(micBinding,
                PushToTalk ? () => Talk(true, cue: true) : () => ToggleMute(cue: true),
                PushToTalk ? () => Talk(false, cue: true) : null);
            Save();
            listening = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
            var token = listening.Token;
            using var stopBindings = token.Register(() =>
            {
                typeBinding.Dispose();
                microphoneBinding.Dispose();
                prompt.Hide();
            });
            ToggleControls(true);
            state.Text = mic == null ? "Typed speech only" : PushToTalk ? "Ready to talk" : "Listening";
            Report("Recordings are saved in " + prefs["recordings_dir"]);
            await Task.Run(() => live.RunAsync(token));
        }
        catch (OperationCanceledException) when (listening?.IsCancellationRequested == true) { }
        catch (Exception e) { Report(e.Message); }
        finally
        {
            prompt?.Dispose();
            prompt = null;
            session = null;
            listening?.Dispose();
            listening = null;
            ToggleControls(false);
        }
    }

    private void ToggleControls(bool running)
    {
        start.Text = running ? "Stop session" : "Start session";
        start.Enabled = setupKeyTask.IsCompleted;
        mute.Enabled = running && MicEnabled;
        mute.Text = PushToTalk ? "Hold to talk" : "Mute mic";
        type.Enabled = running;
        foreach (var control in new Control[] { model, tts, output, mode, folder, browse, playbackPtt })
            control.Enabled = !running;
        sendF13.Enabled = !running && setupKeyTask.IsCompleted;
        apiKey.Enabled = !running && file.Enabled;
        input.Enabled = micShortcut.Enabled = shortcut.Enabled = noise.Enabled = !running && CurrentMode != MicMode.Off;
        reload.Enabled = !running && catalogTask.IsCompleted;
        if (!running) state.Text = "Idle";
    }

    private async Task SendSetupKeyAsync()
    {
        sendF13.Enabled = start.Enabled = false;
        try
        {
            Report("Switch to the other app and activate its keybind recorder now.");
            await Task.Delay(3000, closing.Token);
            using (new PlaybackKey())
                await Task.Delay(250, closing.Token);
            Report("Sent F13.");
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { }
        catch (System.ComponentModel.Win32Exception e) { Report(e.Message); }
        finally { sendF13.Enabled = start.Enabled = true; }
    }

    private void ToggleMute(bool cue = false)
    {
        if (session == null) return;
        bool muted = session.ToggleMute();
        if (cue) MicSounds.Play(!muted);
        mute.Text = muted ? "Unmute mic" : "Mute mic";
        state.Text = muted ? "Mic muted" : "Listening";
    }

    private void Talk(bool pressed, bool cue = false)
    {
        if (session == null) return;
        session.SetTalking(pressed);
        if (cue) MicSounds.Play(pressed);
        state.Text = pressed ? "Recording" : "Ready to talk";
    }

    private async Task ConvertFileAsync()
    {
        if (!HasKey()) return;
        apiKey.Enabled = file.Enabled = false;
        try
        {
            using var dialog = new OpenFileDialog { Filter = "Audio files|*.webm;*.wav;*.mp3;*.m4a;*.flac;*.ogg|All files|*.*" };
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            var api = Client();
            Save();
            using var source = File.OpenRead(dialog.FileName);
            Report("Converting " + Path.GetFileName(dialog.FileName));
            var received = await api.ConvertAsync(source, Path.GetFileName(dialog.FileName), Id(voice), CancellationToken.None);
            Report("Saved " + received);
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { }
        catch (Exception e) { Report(e.Message); }
        finally
        {
            file.Enabled = true;
            apiKey.Enabled = listening == null;
        }
    }

    private async void CloseAsync(object? sender, FormClosingEventArgs e)
    {
        if (canClose) return;
        e.Cancel = true;
        if (closing.IsCancellationRequested) return;
        Enabled = false;
        state.Text = "Closing";
        status.Text = "Finishing any recording already submitted.";
        closing.Cancel();
        await Task.WhenAll(sessionTask, fileTask, catalogTask, setupKeyTask, credits.Pending).ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
        try { Save(); }
        catch (Exception error) { MessageBox.Show(this, error.Message, "Could not save settings"); }
        canClose = true;
        BeginInvoke(Close);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) closing.Dispose();
        base.Dispose(disposing);
    }
}
