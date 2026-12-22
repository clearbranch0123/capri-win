# Assets Provenance & Noncommercial Notice

## Separation of Code License and Asset Terms

The **Capri Windows (`capri-win`)** source code (Python modules under `capri/`, C# / XAML under `desktop/`, Rust sources under `rust/`, PowerShell scripts, tests, and documentation) is licensed under the **MIT License** (see [`LICENSE`](LICENSE)).

**The MIT License does NOT extend to artwork, character sprites, voice reference audio, or fan-derived media under `capri/assets/`.** Those assets are distributed strictly for personal, noncommercial fan-project use only.

## Inventory & Terms (`capri/assets/`)

| Path / Group | Description | Origin & Usage Terms |
|---|---|---|
| `capri/assets/sprites_v2/*` | Primary 2D desktop companion sprites & animations (`idle`, `perch`, `perch_music`, `drag`, `dance`, `sleep`, `wake`, `glitch`, `blink`, `blink_glitch`, `mouth`, `poses.json`) | Original fan-project character sprites and 2D rig animations created specifically for `capri-win`. Strictly noncommercial fan-project use only; not covered by the MIT code license. |
| `capri/assets/capri.ico`, `avatar.png`, `chip.png`, `chip-source.png`, `capri_face_*.png`, `capri_reset_*.png` | App icon, Relic biochip artwork, avatar portraits, and reset dialog artwork | Fan-made / derivative visual assets for Capri. Strictly noncommercial use only. |
| `capri/assets/capri_voice_clean.wav`, `capri_voice_reference.wav` | Optional local voice reference samples for voice synthesis / cloning experiments | Noncommercial / personal reference clips only; **not** covered by the MIT license. Third-party dubbing clips are intentionally excluded from public distribution. Do not redistribute commercially or misrepresent voice identity. |
| `capri/assets/ui_click.wav`, `ui_glitch.wav`, `wake_chirp.wav` | Short synthesized UI audio cues | Generated for Capri UI feedback; bundled for noncommercial/personal use with the app. |

## Third-Party Trademarks & Unofficial Fan-Project Disclaimer

- *Cyberpunk: Edgerunners* and related names/concepts belong to their respective rights holders (**CD PROJEKT RED** / **Studio TRIGGER** / **Netflix**). `capri-win` is an independent, unofficial, noncommercial fan companion project and is **not affiliated with, endorsed by, or associated with CD PROJEKT RED, Studio TRIGGER, or Netflix**.

## Downstream Forks & Packaging

If you redistribute `capri-win` or its wheel/archive with `capri/assets/` included, you **must** retain this `ASSETS_NOTICE.md` file and use the bundled assets strictly for noncommercial purposes. For any commercial fork or redistribution, you **must remove and replace** all noncommercial artwork and audio assets under `capri/assets/` with your own properly licensed assets.
