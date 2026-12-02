# VoiceTransmute

VoiceTransmute is a Windows desktop voice changer built in C#. It sends a completed recording to ElevenLabs Voice Changer and plays the returned MP3 through the output device you choose. Silero runs locally through ONNX Runtime to detect microphone speech. [Voice Changer API](https://elevenlabs.io/docs/api-reference/speech-to-speech/convert) · [SileroVad for .NET](https://www.nuget.org/packages/SileroVad/2.1.0)

## Run on Windows

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). From the project folder, copy `.env.example` to `.env.local` on first setup and enter your ElevenLabs key there. An existing `ELEVENLABS_API_KEY` environment variable takes precedence. The app also reads an existing `.env`.

```powershell
dotnet run
```

The desktop window lists voices by name and remembers the selected name between launches. The initial voice is **Aleena**. You can also paste a voice ID and press Enter to look up its name. The microphone model defaults to `eleven_multilingual_sts_v2` and the typed-speech model to `eleven_multilingual_v2`.

Choose your voice, microphone, playback device, shortcuts, and recordings folder, then select **Start session**. Use headphones or a virtual audio device to keep speaker playback out of your microphone. Voice changes take effect for new requests during a session. Stop the session to change its devices, models, or shortcuts. The window remembers choices in `preferences.json`.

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

The conversion command writes the requested MP3 and the archival pair. Optional desktop launch flags include `--input`, `--output`, `--voice`, `--model`, and `--hotkey`. Device indices come from the `devices` command.

## Python compatibility

On Windows, `python main.py` opens the C# desktop app. On macOS and Linux, the Python console client supports Silero-gated microphone conversion and saves a sent WAV and the returned WAV in `RECORDINGS_DIR`. Install Python 3.11 or later and PortAudio, then run `python -m pip install -r requirements.txt` and `python main.py`. The desktop window and global shortcuts require Windows.
