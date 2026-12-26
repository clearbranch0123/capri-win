# CAPRI-WIN v0.7.2 — Reliable Provider Switching, Auto-Fill Settings & Groq / Local LLM Stability

> **Download the recommended all-in-one installer:** **`Capri-Win-v0.7.2-sc-Setup.exe`** (includes `.NET 10`, installs per-user without admin rights).
> Lightweight option (if `.NET 10 Desktop Runtime` is already installed): **`Capri-Win-v0.7.2-fd-Setup.exe`**. Portable `.zip` builds and **`SHA256SUMS-v0.7.2.txt`** are attached below.

---

## What's New in `v0.7.2`

### 1. Reliable Provider Switching & Smart Settings UI
- **Fixed provider revert after saving:** `config.yaml` is now always the source of truth for `llm.provider` and `llm.model`. Legacy `LLM_PROVIDER` / `LLM_MODEL` entries in `%APPDATA%\Capri\.env` no longer override UI changes and are automatically cleaned up when updating LLM settings.
- **Clean API-key switching:** changing providers in **Settings → LLM Core** now reloads the newly selected provider's API key from `.env` (instead of keeping the previous provider's key in memory).
- **Auto-fill Base URL & Editable Model Dropdown:** picking any provider (except `custom`) automatically fills its **Base URL** and populates an editable **Model** dropdown (`IsEditable="True"`) with recommended models — while still letting you type any custom model ID directly.

### 2. Groq & Local / Custom LLM Tool Stability
- **Compact intent-matched tool schemas:** for **Groq** (strict 6k–8k ITPM free-tier limits) and **local/custom OpenAI-compatible servers** (`ollama`, `lmstudio`, `local`, `custom`), Capri sends a compact core + intent-matched subset of up to 16 tools (~700–1,050 tokens instead of ~6,500 tokens for all 67 schemas), eliminating `413 Request too large` on Groq and preventing context overload on 7B/8B local models.
- **Automatic `413` fallback & tool loop breaker:** automatically retries without tools (or with trimmed history) on `413` / `context_length_exceeded`, and breaks back-to-back repeated tool calls into clean final text synthesis.

### 3. Honest Privacy Boundary & Smooth 12 FPS Showcase
- Clarified local-first storage & zero telemetry vs. cloud API request boundary in `README.md` / `README.ru.md` (aligned with `SECURITY.md`).
- Upgraded `README` animated hero demos (`EN` & `RU`) to smooth native **12 FPS** covering all 9 Micro-HUD & Cyberdeck views.

---

## Verification
- **231/231 tests passing** (`166` Python · `47` C# · `18` Rust, `0` warnings, `clippy -D warnings` clean).
- Upgrading from `v0.7.1` / `v0.7.0` / `v0.6.x` / `v0.5.x` preserves all existing chats, memory, emotions, tasks, and `.env` keys.
- Verify installer integrity:
  ```powershell
  Get-FileHash .\Capri-Win-v0.7.2-sc-Setup.exe -Algorithm SHA256
  ```
