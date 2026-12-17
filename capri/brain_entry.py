"""PyInstaller-safe frozen entrypoint for headless `capri-brain.exe` (zero Qt)."""

from capri.brain.server import main

if __name__ == "__main__":
    raise SystemExit(main())
