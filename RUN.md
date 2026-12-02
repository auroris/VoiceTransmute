# Run VoiceTransmute

1. Install the [.NET 10 SDK for Windows](https://dotnet.microsoft.com/download/dotnet/10.0).
2. In this folder, put your ElevenLabs key in `.env.local` as `ELEVENLABS_API_KEY=your_key`. You can copy `.env.example` if you are setting up a fresh checkout.
3. Run `dotnet run` to open the desktop window.
4. Choose a voice, a playback device, and a recordings folder. Choose **Open mic with mute** or **Push to talk**, set the shortcuts, and click **Start session**.

Press **Shift+Enter** to type a message. Press Enter to speak it or Escape to dismiss it. For typed speech alone, choose **Off (typed speech only)** in the microphone list.

For an existing recording, use **Convert file…** in the window or run the following command.

```powershell
dotnet run -- convert recording.webm output.mp3
```

To build a double-clickable executable, run `dotnet build -c Release` and open `bin\Release\net10.0-windows\VoiceTransmute.exe` from this checkout. Keep it with its build output so it can load the audio libraries.
