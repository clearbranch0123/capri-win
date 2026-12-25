"""Phase 0 guard: verify headless brain/voice/tools modules have ZERO direct or transitive PySide6/shiboken6 imports."""

from __future__ import annotations

import os
import subprocess
import sys

HEADLESS_BRAIN_MODULES = [
    "capri.core.config",
    "capri.core.agent",
    "capri.core.memory",
    "capri.core.sessions",
    "capri.core.emotions",
    "capri.core.initiative",
    "capri.core.policy",
    "capri.core.doctor",
    "capri.core.focus_timer",
    "capri.core.presence",
    "capri.core.mcp_client",
    "capri.core.backup",
    "capri.core.models",
    "capri.core.prompts",
    "capri.core.organizer",
    "capri.core.doc_reader",
    "capri.voice.tts",
    "capri.voice.stt",
    "capri.voice.wake",
    "capri.voice.barge_in",
    "capri.voice.ptt",
    "capri.brain",
    "capri.brain.protocol",
    "capri.brain.pipe_server",
    "capri.brain.handlers_chat",
    "capri.brain.handlers_config",
    "capri.brain.handlers_memory",
    "capri.brain.handlers_sessions",
    "capri.brain.handlers_v06",
    "capri.brain.handlers_voice",
    "capri.brain.service",
    "capri.brain.client",
    "capri.brain.server",
    "capri.brain.living_loop",
    "capri.tools.registry",
    "capri.tools.screen",
    "capri.tools.shell",
    "capri.tools.fs",
    "capri.tools.browser",
    "capri.tools.web",
    "capri.tools.media",
    "capri.tools.desktop",
    "capri.tools.organizer",
    "capri.tools.clipboard",
    "capri.tools.win_controls",
]

_BLOCKER_PREAMBLE = """
import importlib, sys

class _BlockQtFinder:
    def find_spec(self, fullname, path=None, target=None):
        top = fullname.split(".", 1)[0]
        if top in ("PySide6", "shiboken6"):
            raise ImportError(f"Blocked forbidden Qt import in headless brain: {fullname}")
        return None

sys.meta_path.insert(0, _BlockQtFinder())
"""


def test_headless_brain_modules_import_without_pyside6(tmp_path):
    code = (
        _BLOCKER_PREAMBLE
        + f"modules = {HEADLESS_BRAIN_MODULES!r}\n"
        + "for mod in modules:\n"
        + "    importlib.import_module(mod)\n"
        + "assert 'PySide6' not in sys.modules, 'PySide6 loaded transitively'\n"
        + "assert 'shiboken6' not in sys.modules, 'shiboken6 loaded transitively'\n"
        + "print('HEADLESS_BRAIN_CLEAN', len(modules))\n"
    )
    env = dict(os.environ)
    env["CAPRI_CONFIG_DIR"] = str(tmp_path / "cfg")
    env["CAPRI_RUNTIME_DIR"] = str(tmp_path / "rt")
    proc = subprocess.run(
        [sys.executable, "-c", code],
        capture_output=True,
        text=True,
        env=env,
        timeout=30,
    )
    assert proc.returncode == 0, (
        f"Headless brain modules pulled Qt/PySide6!\nSTDOUT:\n{proc.stdout}\nSTDERR:\n{proc.stderr}"
    )
    assert "HEADLESS_BRAIN_CLEAN" in proc.stdout


def test_qt_import_blocker_catches_transitive_import():
    """Self-test ensuring the meta_path blocker reliably fails on direct or nested PySide6 imports."""
    code = _BLOCKER_PREAMBLE + "\nimport PySide6.QtCore\n"
    proc = subprocess.run([sys.executable, "-c", code], capture_output=True, text=True, timeout=15)
    assert proc.returncode != 0
    assert "Blocked forbidden Qt import in headless brain: PySide6" in proc.stderr
