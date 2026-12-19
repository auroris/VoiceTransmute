# Run VoiceTransmute

1. Install the [.NET 10 SDK for Windows](https://dotnet.microsoft.com/download/dotnet/10.0).
2. Run `dotnet run` in this folder to open the desktop window.
3. Select **API key…** and enter your ElevenLabs key. Check the permission results. If you change access in ElevenLabs, select **Revalidate**. Select **Save** to store the key in `preferences.json` for your Windows account.
4. Choose a voice, a playback device, and a recordings folder. Choose a microphone mode and click **Start session**. In **Open mic with mute** or **Push to talk**, select **No keybinding** to control the mic with the on-screen button alone. In **Off** mode the app skips mic capture and ignores global hotkeys. Click **Type to speak** to enter text.

To reuse a saved key, open **API key…** and choose **Copy saved key**. **Show** and **Hide** control visibility of the text in the field.

Press **Shift+Enter** to type a message. Press Enter to speak it or Escape to dismiss it. For typed speech alone, choose **Off (typed speech only)** in the microphone list.

Select **Voice settings…** beside the text-to-speech model to adjust Similarity and Stability for new typed lines. Eleven v3 offers Stability presets only. **Save** remembers your choices locally for the selected voice and model. **Use ElevenLabs defaults** resets just that combination.

For an existing recording, use **Convert file…** in the window or run the following command.

```powershell
dotnet run -- convert recording.webm output.mp3
```

To build a double-clickable executable, run `dotnet build -c Release` and open `bin\Release\net10.0-windows\VoiceTransmute.exe` from this checkout. Keep it with its build output so it can load the audio libraries.
