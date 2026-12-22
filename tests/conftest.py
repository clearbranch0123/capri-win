from __future__ import annotations

import atexit
import os
import shutil
import tempfile

# Strictly isolate all pytest runs from the user's real %APPDATA%\Capri profile
_TEST_CFG_DIR = tempfile.mkdtemp(prefix="capri_win_pytest_cfg_")
os.environ["CAPRI_CONFIG_DIR"] = _TEST_CFG_DIR
os.environ.setdefault("CAPRI_DISABLE_KEYRING", "1")
os.environ.setdefault("CAPRI_AVATAR_SOCKET", f"capri-avatar-pytest-{os.getpid()}")
atexit.register(lambda: shutil.rmtree(_TEST_CFG_DIR, ignore_errors=True))
