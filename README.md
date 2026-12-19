# VoiceTransmute

VoiceTransmute is a Windows desktop voice changer built in C#. It sends a completed recording to ElevenLabs Voice Changer and plays the returned MP3 through the output device you choose. Silero runs locally through ONNX Runtime to detect microphone speech. [Voice Changer API](https://elevenlabs.io/docs/api-reference/speech-to-speech/convert) · [SileroVad for .NET](https://www.nuget.org/packages/SileroVad/2.1.0)

## Run on Windows

Open `VoiceTransmute.exe` from the Windows release. To run from source, install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and run the following from the project folder.

```powershell
dotnet run
```

Select **API key…** and paste or type your [ElevenLabs key](https://elevenlabs.io/app/settings/api-keys). The window checks the key automatically. Select **Save** to apply it immediately. Both the desktop app and command-line conversion use the key in `preferences.json`. Windows encrypts it for your user account. If you used an earlier version, enter your key here once. VoiceTransmute no longer reads environment files or environment variables.

To reuse the saved key, open **API key…** and select **Copy saved key**. This copies the stored key even if you've typed a replacement and haven't saved it. The button asks Windows to exclude the key from clipboard history and cloud sync. The key remains on the current clipboard until you replace or clear it.

Select **Show** to read the current field and **Hide** to mask it again. Switching to another window also hides the key. You can close the dialog with **Cancel** after retrieving the key.

### API key permissions

For all features, grant **Voice Changer** and **Text to Speech** access, plus **Read** access to **Voices**, **Models**, and **User**. The key window shows which feature uses each permission. After editing permissions in ElevenLabs, select **Revalidate** to check again.

A green check indicates access and a red X indicates a denial or an invalid key. **Unverified** means the check was inconclusive. You can save a key with limited permissions. The two speech checks use an empty text string and a WAV header with no audio samples, each with a placeholder voice ID. The app infers access from the specific errors returned by those endpoints.

### Start a session

The desktop window lists voices by name and remembers the selected name between launches. The initial voice is **Aleena**. You can also paste a voice ID and press Enter to look up its name. The microphone model defaults to `eleven_multilingual_sts_v2` and the typed-speech model to `eleven_multilingual_v2`.

Choose your voice, microphone, playback device, shortcuts, and recordings folder, then select **Start session**. Use headphones or a virtual audio device to keep speaker playback out of your microphone. Voice changes take effect for new requests during a session. Stop the session to change its devices, models, or shortcuts. The window remembers choices in `preferences.json`.

The device lists refresh when opened. **Start session** opens the selected playback device and, if enabled, the microphone. Named devices stay selected when Windows renumbers them. **Windows default** follows the system default.

Changing the Windows default input also reconnects playback, including in typed-only mode, so a virtual cable can recover when its recording side changes. If a device disconnects, VoiceTransmute tries to reopen it up to four times, waiting 250 ms before each attempt. If all four fail, the session ends. **Stop session** cancels pending retries.

## Speaking and typing

The credit bar shows the remaining and total ElevenLabs credits for the current billing period. It refreshes on launch and after each generation. Select **Refresh** next to the balance to check at any time. The meter uses the API key’s **User → Read** permission.

| Control | Behavior |
| --- | --- |
| **Open mic with mute** | Silero detects speech at 16 kHz. After roughly 300 ms of silence, the app submits the phrase. **Mute mic** or the configured mute shortcut toggles capture for conversion. |
| **Push to talk** | Hold the configured shortcut or the **Hold to talk** button. Release to submit. Long uninterrupted holds are divided into four-minute recordings. |
| **Type to speak** | The global shortcut or the on-screen button opens an always-on-top text box. Enter or **Speak** submits. Escape cancels. Typed speech uses the current voice and output device, including while the mic is muted. |
| **Off (typed speech only)** | Choose this microphone option to use the text box without opening a microphone. |
| **Convert file…** | Select a recording, such as WebM or WAV. The app saves the original and the converted MP3 in the recordings folder. This works while the session is stopped. |

The typing shortcut defaults to **Shift+Enter**. Push-to-talk defaults to **Mouse4**. Pick a preset or enter a keyboard combination such as `Ctrl+Alt+V`. `Mouse4` and `Mouse5` are the two mouse side buttons. Choose **off** to use the corresponding on-screen control alone. Each active global shortcut is reserved while the session runs.

### Typed voice settings

Choose a voice and a text-to-speech model, then select **Voice settings…**. Raise **Similarity** to follow the original voice more closely. Lower **Stability** for more expression or raise it for a steadier delivery. The sliders start at 75% similarity and 50% stability. [Eleven v3](https://elevenlabs.io/docs/eleven-creative/playground/text-to-speech) offers **Creative**, **Natural**, and **Robust** stability presets and has no similarity slider.

Until you select **Save**, VoiceTransmute uses the voice settings from ElevenLabs. It saves your adjustments locally in `preferences.json` for each voice ID and model ID together. **Use ElevenLabs defaults** clears only the selected pair. Neither action changes your ElevenLabs account.

You can adjust settings during a session. Each typed line keeps the settings it had when you submitted it. Microphone and file conversions are unaffected.

## Saved recordings

Every request gets a timestamp and unique ID. The default recordings folder is the project directory when running from this checkout. Choose another directory with **Browse…**.

| Request | Sent file | Received file |
| --- | --- | --- |
| Microphone or push-to-talk | `vt-…-sent.wav`, the exact uploaded WAV | `vt-…-received.mp3`, the original ElevenLabs response |
| File conversion | `vt-…-sent.webm`, or the source file's extension and bytes | `vt-…-received.mp3` |
| Typed speech | `vt-…-sent.txt`, the submitted text | `vt-…-received.mp3` |

Files in each pair share a basename. If ElevenLabs rejects a request, its input remains available and the window displays the error. Generated files, preferences, and local keys are ignored by Git in this checkout.

## Command line

```powershell
dotnet run -- convert recording.webm output.mp3
dotnet run -- convert recording.wav output.mp3 --voice S9AUzrVuj5nElOcWrzo1
dotnet run -- devices
```

The conversion command uses the saved voice and model unless you pass `--voice` or `--model`. It writes the requested MP3 and the archival pair. Optional desktop launch flags include `--input`, `--output`, `--voice`, `--model`, and `--hotkey`. Device indices come from the `devices` command.
