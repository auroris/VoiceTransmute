"""Launch the Windows desktop app or the Python microphone client on macOS/Linux."""

import sys

if __name__ == "__main__" and sys.platform == "win32":
    from pathlib import Path
    import subprocess

    project = Path(__file__).resolve().with_name("VoiceTransmute.csproj")
    raise SystemExit(subprocess.call(["dotnet", "run", "--project", str(project), "--", *sys.argv[1:]]))

import argparse
import asyncio
import threading
import time

import httpx
import sounddevice as sd

import config
from api_client import convert, fetch_usage
from playback import AudioPlayer
from ui import fetch_sts_models, fetch_voices, pick_device, pick_model, pick_voice, save_selections, voice_switcher
from vad import UtteranceDetector, SpeechStart, SpeechEnd


async def run(input_device: int, output_device: int, voices: list[dict]):
    detector = UtteranceDetector()
    player = AudioPlayer(device_index=output_device)
    loop = asyncio.get_running_loop()
    events = asyncio.Queue()
    requests = asyncio.Queue(maxsize=8)
    gate_lock = threading.Lock()
    muted = False
    phrase = None
    phrase_voice = None

    def enqueue(data, voice):
        try:
            requests.put_nowait((data, voice))
        except asyncio.QueueFull:
            print("  Speech queue is full. Skipped microphone phrase.", file=sys.stderr)

    def capture(indata, frames, time_info, status):
        nonlocal phrase, phrase_voice
        if status:
            print(f"  [capture] {status}", file=sys.stderr)
        with gate_lock:
            if muted:
                return
            for event in detector.process(indata[:, 0]):
                if isinstance(event, SpeechStart):
                    phrase = bytearray(event.audio)
                    phrase_voice = config.VOICE_ID
                elif phrase is not None:
                    phrase.extend(event.audio)
                    if isinstance(event, SpeechEnd) or len(phrase) >= 30 * config.CAPTURE_SAMPLE_RATE * 2:
                        loop.call_soon_threadsafe(enqueue, bytes(phrase), phrase_voice)
                        phrase = None if isinstance(event, SpeechEnd) else bytearray()

    async with httpx.AsyncClient(headers={"xi-api-key": config.ELEVENLABS_API_KEY}, timeout=300.0) as client:
        async def work():
            last_usage = 0
            while True:
                request = await requests.get()
                if request is None:
                    return
                data, voice = request
                try:
                    player.enqueue(await convert(client, data, voice))
                except Exception as error:
                    print(f"  Conversion failed: {error}", file=sys.stderr)
                if time.monotonic() - last_usage > 60:
                    last_usage = time.monotonic()
                    usage = await fetch_usage(client)
                    if usage:
                        print(f"  [usage] {usage[0]:,}/{usage[1]:,}")

        worker = asyncio.create_task(work())
        threading.Thread(target=voice_switcher, args=(voices, loop, events), daemon=True).start()
        player.start()
        try:
            with sd.InputStream(samplerate=config.CAPTURE_SAMPLE_RATE, channels=1, dtype="int16",
                                device=input_device, blocksize=512, callback=capture):
                print("Listening. Commands: v to switch voice, m to mute, q to quit.")
                while True:
                    command = await events.get()
                    if command == "quit":
                        break
                    if command in ("mute", "unmute"):
                        with gate_lock:
                            muted = command == "mute"
                            detector.reset()
                            phrase = None
                        print("Microphone muted." if muted else "Microphone listening.")
        finally:
            while not requests.empty():
                requests.get_nowait()
            requests.put_nowait(None)
            try:
                await worker
            finally:
                player.stop()


def main():
    parser = argparse.ArgumentParser(description="ElevenLabs microphone voice changer")
    parser.add_argument("--input", type=int, help="Input device index")
    parser.add_argument("--output", type=int, help="Output device index")
    parser.add_argument("--voice", help="Voice ID")
    parser.add_argument("--model", help="Voice changer model ID")
    args = parser.parse_args()
    if not config.ELEVENLABS_API_KEY:
        parser.exit(1, "Set ELEVENLABS_API_KEY in .env.local or the environment.\n")
    input_dev = args.input if args.input is not None else pick_device("input")
    output_dev = args.output if args.output is not None else pick_device("output")
    try:
        voices = fetch_voices()
    except httpx.HTTPError as error:
        print(f"Voice list unavailable: {error}")
        voices = []
    config.VOICE_ID = args.voice or pick_voice(voices)
    if args.model:
        config.MODEL_ID = args.model
    else:
        try:
            models = fetch_sts_models()
        except httpx.HTTPError as error:
            print(f"Model list unavailable: {error}")
            models = []
        config.MODEL_ID = pick_model(models)
    save_selections(sd.query_devices(input_dev)["name"], sd.query_devices(output_dev)["name"],
                    config.VOICE_ID, config.MODEL_ID)
    try:
        asyncio.run(run(input_dev, output_dev, voices))
    except KeyboardInterrupt:
        pass


if __name__ == "__main__":
    main()
