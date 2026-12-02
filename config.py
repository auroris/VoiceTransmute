"""Configuration for the Python microphone client."""

import os
from pathlib import Path
from dotenv import load_dotenv

ROOT = Path(__file__).resolve().parent
load_dotenv(ROOT / ".env.local")
load_dotenv(ROOT / ".env")

ELEVENLABS_API_KEY = os.environ.get("ELEVENLABS_API_KEY", "")
VOICE_ID = os.environ.get("ELEVENLABS_VOICE_ID") or "S9AUzrVuj5nElOcWrzo1"
MODEL_ID = os.environ.get("ELEVENLABS_MODEL_ID") or "eleven_multilingual_sts_v2"
API_BASE = "https://api.elevenlabs.io/v1/voice-changer"
REMOVE_BACKGROUND_NOISE = os.environ.get("REMOVE_BACKGROUND_NOISE", "").lower() in ("1", "true", "yes")
RECORDINGS_DIR = ROOT / (os.environ.get("RECORDINGS_DIR") or ".")

CAPTURE_SAMPLE_RATE = 16000
PLAYBACK_SAMPLE_RATE = 22050
PLAYBACK_CHANNELS = 1
PLAYBACK_DTYPE = "int16"

VAD_THRESHOLD = 0.65
SILENCE_DURATION_MS = 300
VAD_PRE_SPEECH_BUFFER_MS = 300
