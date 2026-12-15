namespace VoiceTransmute;

internal sealed class CreditMeter : TableLayoutPanel
{
    private readonly HttpClient http;
    private readonly CancellationToken closing;
    private readonly Label balance = new() { AutoSize = true, Text = "Loading credit balance…" };
    private readonly ProgressBar bar = new() { Dock = DockStyle.Fill, AccessibleName = "Credits remaining", Maximum = 1000 };
    private readonly LinkLabel refresh = new() { AutoSize = true, Text = "Refresh", AccessibleName = "Refresh credit balance" };
    private bool refreshAgain;
    public Task Pending { get; private set; } = Task.CompletedTask;

    public CreditMeter(HttpClient http, CancellationToken closing)
    {
        this.http = http;
        this.closing = closing;
        Dock = DockStyle.Fill;
        AutoSize = true;
        ColumnCount = RowCount = 2;
        Padding = new Padding(0, 0, 0, 6);
        ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        RowStyles.Add(new RowStyle(SizeType.AutoSize));
        RowStyles.Add(new RowStyle(SizeType.Absolute, 16));
        Controls.Add(balance, 0, 0);
        Controls.Add(refresh, 1, 0);
        Controls.Add(bar, 0, 1);
        SetColumnSpan(bar, 2);
        bar.Visible = false;
        refresh.LinkClicked += (_, _) => RefreshBalance();
    }

    // All triggers arrive on the UI thread. A generation finishing during a read needs a fresh snapshot.
    public void RefreshBalance()
    {
        if (closing.IsCancellationRequested) return;
        if (!Pending.IsCompleted) { refreshAgain = true; return; }
        Pending = ReadBalanceAsync();
    }

    public void ResetBalance()
    {
        bar.Visible = false;
        bar.AccessibleDescription = null;
        balance.Text = "Loading credit balance…";
        RefreshBalance();
    }

    private async Task ReadBalanceAsync()
    {
        refresh.Enabled = false;
        if (!http.DefaultRequestHeaders.Contains("xi-api-key"))
        {
            balance.Text = "Select API key… to connect to ElevenLabs.";
            return;
        }
        try
        {
            do
            {
                refreshAgain = false;
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(closing);
                timeout.CancelAfter(TimeSpan.FromSeconds(10));
                var (remaining, total) = await ElevenLabs.CreditsAsync(http, timeout.Token);
                if (closing.IsCancellationRequested) return;
                balance.Text = $"{remaining:N0} / {total:N0} credits remaining";
                bar.AccessibleDescription = balance.Text;
                bar.Value = total == 0 ? 0 : (int)Math.Round(bar.Maximum * (decimal)remaining / total);
                bar.Visible = true;
            } while (refreshAgain && !closing.IsCancellationRequested);
        }
        catch (OperationCanceledException) when (closing.IsCancellationRequested) { }
        catch (Exception error)
        {
            bar.Visible = false;
            balance.Text = error is HttpRequestException { StatusCode: System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.Unauthorized }
                ? "Credits unavailable. Check the API key and its User → Read permission."
                : "Credit balance unavailable. Refresh to try again.";
        }
        finally { if (!closing.IsCancellationRequested) refresh.Enabled = true; }
    }
}
