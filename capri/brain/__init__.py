"""Headless Python Brain service & Win32 Named Pipe IPC (`\\\\.\\pipe\\capri-brain-<user>`)."""

from .client import BrainIpcClient
from .protocol import (
    BRAIN_IPC_MAX_LINE_BYTES,
    BRAIN_IPC_SDDL,
    BRAIN_IPC_VERSION,
    get_brain_pipe_name,
)
from .service import CapriBrainService

__all__ = [
    "BRAIN_IPC_MAX_LINE_BYTES",
    "BRAIN_IPC_SDDL",
    "BRAIN_IPC_VERSION",
    "BrainIpcClient",
    "CapriBrainService",
    "get_brain_pipe_name",
]
