using System.Security.Cryptography;

namespace VoiceTransmute;

internal sealed class ApiKeyDialog : Form
{
    private readonly HttpClient http;
    private readonly Settings settings;
    private readonly TextBox entry = new() { UseSystemPasswordChar = true, AccessibleName = "ElevenLabs API key",
        Font = new Font("Consolas", 10), Anchor = AnchorStyles.Left | AnchorStyles.Right,
        PlaceholderText = "Paste or type your ElevenLabs API key" };
    private readonly Button revalidate = new() { Text = "Revalidate", AutoSize = true, Enabled = false };
    private readonly Button save = new() { Text = "Save", AutoSize = true, Enabled = false };
    private readonly Label summary = new() { AutoSize = true, Margin = new Padding(3, 12, 3, 12) };
    private readonly Label[] results = new Label[ApiPermission.Required.Length];
    private CancellationTokenSource? validation;

    public ApiKeyDialog(Settings settings, HttpClient http)
    {
        this.settings = settings;
        this.http = http;
        Text = "ElevenLabs API key";
        Font = new Font("Segoe UI", 10);
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        BackColor = Color.FromArgb(242, 245, 247);

        var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 3, Padding = new Padding(18) };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        Controls.Add(layout);
        var bold = new Font(Font, FontStyle.Bold);
        layout.Controls.Add(new Label { Text = "ElevenLabs API key", Font = bold, AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
        entry.Text = settings.ApiKey ?? "";
        layout.Controls.Add(entry, 0, 1);
        var show = new Button { Text = "Show", AutoSize = true, Enabled = entry.TextLength > 0 };
        layout.Controls.Add(show, 1, 1);
        layout.Controls.Add(revalidate, 2, 1);
        var copy = new Button { Text = "Copy saved key", AutoSize = true, Anchor = AnchorStyles.Right,
            Enabled = !string.IsNullOrEmpty(settings.ApiKey) };
        layout.Controls.Add(copy, 1, 0);
        layout.SetColumnSpan(copy, 2);

        void ShowKey(bool visible)
        {
            entry.UseSystemPasswordChar = !visible;
            show.Text = visible ? "Hide" : "Show";
        }
        show.Click += (_, _) => ShowKey(entry.UseSystemPasswordChar);
        Deactivate += (_, _) =>
        {
            ShowKey(false);
            copy.Text = "Copy saved key";
        };
        copy.Click += (_, _) =>
        {
            if (settings.ApiKey is not { Length: > 0 } key) return;
            try
            {
                var data = new DataObject();
                data.SetText(key);
                // Ask Windows to omit the key from clipboard history and cloud sync.
                using var marker = new MemoryStream([1]);
                data.SetData("ExcludeClipboardContentFromMonitorProcessing", false, marker);
                Clipboard.SetDataObject(data, copy: true);
                copy.Text = "Key copied";
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                MessageBox.Show(this, "Couldn't copy the saved key. Try again.", Text);
            }
        };
        copy.Leave += (_, _) => copy.Text = "Copy saved key";

        var grid = new TableLayoutPanel { AutoSize = true, ColumnCount = 3, Dock = DockStyle.Fill, BackColor = Color.White,
            Padding = new Padding(10, 8, 10, 8), Margin = new Padding(3, 12, 3, 0), MinimumSize = new Size(610, 0) };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.Controls.Add(grid, 0, 2);
        layout.SetColumnSpan(grid, 3);
        foreach (var heading in new[] { "Permission", "Used for", "Status" })
            grid.Controls.Add(new Label { Text = heading, AutoSize = true, Font = bold, Margin = new Padding(4, 3, 12, 6) });
        for (int i = 0; i < results.Length; i++)
        {
            var permission = ApiPermission.Required[i];
            Label Cell(string text) => new() { AutoSize = true, Text = text, Margin = new Padding(4, 5, 12, 5) };
            grid.Controls.Add(Cell(permission.Name));
            grid.Controls.Add(Cell(permission.Purpose));
            results[i] = Cell("—");
            results[i].MinimumSize = new Size(105, 0);
            grid.Controls.Add(results[i]);
        }
        layout.Controls.Add(summary, 0, 3);
        layout.SetColumnSpan(summary, 3);
        var cancel = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };
        var buttons = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false, Margin = Padding.Empty };
        buttons.Controls.AddRange([cancel, save]);
        if (settings.HasSavedKey)
        {
            var remove = new Button { Text = "Remove saved key", AutoSize = true, Margin = new Padding(3, 3, 24, 3) };
            remove.Click += (_, _) =>
            {
                if (MessageBox.Show(this, "Remove the saved API key from preferences.json?", Text,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
                    SaveKey(null);
            };
            buttons.Controls.Add(remove);
        }
        layout.Controls.Add(buttons, 0, 4);
        layout.SetColumnSpan(buttons, 3);
        AcceptButton = save;
        CancelButton = cancel;
        Shown += async (_, _) =>
        {
            entry.SelectAll();
            await ValidateKeyAsync(manual: settings.ApiKey != null);
        };
        entry.TextChanged += async (_, _) =>
        {
            show.Enabled = entry.TextLength > 0;
            if (!show.Enabled) ShowKey(false);
            await ValidateKeyAsync(manual: false);
        };
        revalidate.Click += async (_, _) => await ValidateKeyAsync(manual: true);
        save.Click += (_, _) => SaveKey(entry.Text.Trim());
        FormClosing += (_, _) => validation?.Cancel();
    }

    private async Task ValidateKeyAsync(bool manual)
    {
        validation?.Cancel();
        var key = entry.Text.Trim();
        save.Enabled = false;
        foreach (var result in results)
        {
            result.ForeColor = SystemColors.GrayText;
            result.Text = "—";
        }
        revalidate.Enabled = key.Length > 0 && key.All(c => c is >= '!' and <= '~');
        if (!revalidate.Enabled)
        {
            summary.Text = key.Length > 0 ? "Remove spaces and line breaks from the key."
                : settings.HasSavedKey && settings.ApiKey == null ? "Windows couldn't read the saved key. Enter a replacement."
                : "Enter a key to check your permissions.";
            return;
        }

        // Avoid sending partial keys as the user types. Revalidate also supports other key formats.
        if (!manual && key.Length < (key.StartsWith("sk_", StringComparison.Ordinal) ? 51 : 32))
        {
            summary.Text = "Finish entering the key or select Revalidate to check it now.";
            return;
        }

        using var current = new CancellationTokenSource();
        validation = current;
        revalidate.Enabled = false;
        summary.Text = "Checking permissions…";
        try
        {
            if (!manual) await Task.Delay(450, current.Token);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(current.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(12));
            var checks = await Task.WhenAll(ApiPermission.Required.Select(async (permission, i) =>
            {
                var access = await permission.CheckAsync(http, key, timeout.Token);
                if (!current.IsCancellationRequested)
                {
                    (results[i].Text, results[i].ForeColor) = access switch
                    {
                        Access.Granted => ("✓ Granted", Color.DarkGreen),
                        Access.Denied => ("✕ Denied", Color.Firebrick),
                        Access.InvalidKey => ("✕ Invalid key", Color.Firebrick),
                        _ => ("? Unverified", Color.DarkGoldenrod)
                    };
                }
                return access;
            }));
            if (current.IsCancellationRequested) return;
            var invalid = checks.Contains(Access.InvalidKey);
            summary.Text = invalid ? "ElevenLabs rejected this key. Check it and try again."
                : checks.Contains(Access.Unverified) ? "Some checks were inconclusive. Select Revalidate to try again."
                : checks.Contains(Access.Denied) ? "Some features lack access. Update permissions in ElevenLabs and revalidate."
                : "All five permissions granted.";
            save.Enabled = !invalid;
        }
        catch (OperationCanceledException) when (current.IsCancellationRequested) { }
        finally
        {
            if (validation == current)
            {
                validation = null;
                if (!current.IsCancellationRequested) revalidate.Enabled = true;
            }
        }
    }

    private void SaveKey(string? key)
    {
        try
        {
            settings.SaveApiKey(key);
            DialogResult = DialogResult.OK;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException)
        {
            MessageBox.Show(this, "Couldn't protect or save the API key. Check that preferences.json is writable.", Text);
        }
    }
}
