"""ElevenLabs Voice Changer and recording pairs for the Python microphone client."""

import io
import os
from datetime import datetime
from pathlib import Path
from urllib.parse import quote
from uuid import uuid4
import wave

import httpx

import config


async def fetch_usage(client: httpx.AsyncClient) -> tuple[int, int] | None:
    try:
        response = await client.get("https://api.elevenlabs.io/v1/user", timeout=10.0)
        response.raise_for_status()
        subscription = response.json()["subscription"]
        return subscription["character_count"], subscription["character_limit"]
    except (httpx.HTTPError, KeyError, ValueError) as error:
        print(f"  [usage] {error}")
        return None


async def convert(client: httpx.AsyncClient, pcm: bytes, voice: str) -> bytes:
    folder = Path(config.RECORDINGS_DIR)
    folder.mkdir(parents=True, exist_ok=True)
    prefix = f"vt-{datetime.now():%Y%m%d-%H%M%S}-{uuid4().hex}"
    sent = folder / f"{prefix}-sent.wav"
    with wave.open(str(sent), "wb") as audio:
        audio.setparams((1, 2, config.CAPTURE_SAMPLE_RATE, 0, "NONE", ""))
        audio.writeframes(pcm)

    with sent.open("rb") as audio:
        response = await client.post(
            f"{config.API_BASE}/{quote(voice, safe='')}",
            params={"output_format": "wav_22050"},
            data={"model_id": config.MODEL_ID,
                  "remove_background_noise": str(config.REMOVE_BACKGROUND_NOISE).lower()},
            files={"audio": ("utterance.wav", audio, "audio/wav")},
        )
    response.raise_for_status()
    if not response.content:
        raise ValueError("ElevenLabs returned empty audio.")
    received = folder / f"{prefix}-received.wav"
    temporary = received.with_suffix(".wav.partial")
    try:
        temporary.write_bytes(response.content)
        os.replace(temporary, received)
    finally:
        temporary.unlink(missing_ok=True)
    print(f"  Saved {sent.name} and {received.name}")
    with wave.open(io.BytesIO(response.content), "rb") as audio:
        if (audio.getnchannels(), audio.getsampwidth(), audio.getframerate()) != (1, 2, config.PLAYBACK_SAMPLE_RATE):
            raise ValueError(f"Unexpected playback format in {received}")
        return audio.readframes(audio.getnframes())
