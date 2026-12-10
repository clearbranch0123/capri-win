"""
CAPRI-WIN // Native Windows Audio Input Device Discovery & Mic Calibration.
Zero-Linux replacement for PipeWire audio helpers using `sounddevice` (WASAPI / MME / DirectSound).
"""

from __future__ import annotations

import time
from dataclasses import dataclass
from typing import Callable, Optional

import numpy as np


@dataclass(frozen=True)
class AudioInputDevice:
    index: int
    name: str
    description: str = ""
    channels: int = 1
    is_default: bool = False


def list_input_devices() -> list[AudioInputDevice]:
    """List available Windows microphone input devices via `sounddevice`."""
    try:
        import sounddevice as sd

        devs = sd.query_devices()
        default_in = None
        try:
            default_pair = sd.default.device
            if isinstance(default_pair, (list, tuple)) and len(default_pair) >= 1:
                default_in = int(default_pair[0])
            elif isinstance(default_pair, int):
                default_in = default_pair
        except Exception:
            default_in = None

        out: list[AudioInputDevice] = []
        seen_names: set[str] = set()
        for idx, d in enumerate(devs):
            max_in = int(d.get("max_input_channels", 0) or 0)
            if max_in <= 0:
                continue
            name = str(d.get("name", "") or "").strip()
            if not name or name in seen_names:
                continue
            seen_names.add(name)
            out.append(
                AudioInputDevice(
                    index=idx,
                    name=name,
                    description=name,
                    channels=max_in,
                    is_default=(idx == default_in),
                )
            )
        return out
    except Exception:
        return []


def resolve_sounddevice_input(preferred: str = "") -> Optional[int]:
    """Resolve a configured device name or numeric index into a `sounddevice` input device index."""
    pref = (preferred or "").strip()
    if not pref or pref.lower() in ("default", "auto", "system"):
        return None
    if pref.isdigit():
        return int(pref)
    low = pref.lower()
    for d in list_input_devices():
        if d.name.lower() == low or low in d.name.lower():
            return d.index
    return None


def compute_chunk_rms(samples) -> float:
    """Compute root-mean-square energy of an audio chunk."""
    arr = np.asarray(samples, dtype=np.float32)
    if arr.size == 0:
        return 0.0
    return float(np.sqrt(np.mean(np.square(arr))))


def rms_to_meter_percent(rms: float) -> int:
    """Map raw RMS energy (0.0..0.25) to UI meter percentage (0..100)."""
    return max(0, min(100, int(round(min(1.0, float(rms) / 0.16) * 100.0))))


@dataclass(frozen=True)
class CalibrationResult:
    noise_floor_rms: float
    speech_peak_rms: float
    recommended_threshold: float
    note: str = ""


def recommend_barge_in_threshold(noise_samples: list[float], speech_samples: list[float]) -> CalibrationResult:
    """Compute recommended barge-in RMS threshold from noise and speech samples."""
    noise_floor = float(np.percentile(noise_samples, 80)) if noise_samples else 0.008
    speech_peak = float(np.percentile(speech_samples, 80)) if speech_samples else 0.06
    thr = compute_recommended_barge_in_threshold(noise_floor, speech_peak)
    return CalibrationResult(
        noise_floor_rms=round(noise_floor, 5),
        speech_peak_rms=round(speech_peak, 5),
        recommended_threshold=thr,
        note=f"Шум: {noise_floor:.4f}, речь: {speech_peak:.4f} → порог {thr:.4f}",
    )


def compute_recommended_barge_in_threshold(ambient_rms: float, speech_rms: float) -> float:
    """Compute a robust barge-in RMS threshold between ambient noise floor and user speech."""
    amb = max(0.002, float(ambient_rms))
    sp = max(amb * 2.0, float(speech_rms))
    mid = amb + (sp - amb) * 0.35
    return round(max(0.012, min(0.18, mid)), 4)


def sample_input_rms(
    duration_s: float = 2.0,
    input_device: str = "",
    sample_rate: int = 16000,
    on_level: Optional[Callable[[float], None]] = None,
) -> float:
    """Record `duration_s` from microphone and return average RMS energy."""
    import sounddevice as sd

    dev = resolve_sounddevice_input(input_device)
    kwargs: dict = {
        "samplerate": sample_rate,
        "channels": 1,
        "dtype": "float32",
        "blocksize": 1600,
    }
    if dev is not None:
        kwargs["device"] = dev

    samples: list[float] = []
    deadline = time.monotonic() + max(0.3, float(duration_s))
    with sd.InputStream(**kwargs) as stream:
        while time.monotonic() < deadline:
            data, _ = stream.read(1600)
            rms = float(np.sqrt(np.mean(np.square(data, dtype=np.float32))))
            samples.append(rms)
            if on_level is not None:
                try:
                    on_level(min(1.0, rms * 6.0))
                except Exception:
                    pass
    return float(np.mean(samples)) if samples else 0.015
