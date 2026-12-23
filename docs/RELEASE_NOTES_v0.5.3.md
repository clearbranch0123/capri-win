# ⚡ Capri for Windows 11 — v0.5.3

**Living conflict emotion engine fix** and **sharper Project Capricorn persona** under provocation (RU & EN).

---

## ✨ What's Changed

### 🔥 Emotion Engine Consistency (`capri/core/emotions.py`)
- **Fixed `ANNOYED` / `0/100` irritation desync:** when the model sets `mood: "annoyed"` (confidence ≥ 0.6) or a message matches hostile/provocative patterns (`HARD_RUDE_RE` / `TOXIC_PROVOCATION_RE`), `apply_appraisal()` enforces `category="RUDE"`, nonzero irritation increase, and trust loss.
- **Provocation detection & trust-drift lock:** added `TOXIC_PROVOCATION_RE` (RU & EN mockery/taunts), scaled sustained hostility (`negative_streak >= 3` up to `+22` irritation / `-6` trust), and blocked passive `+1` trust gain while `mood == "annoyed"` or `irritation >= 20`.
- **Tiered anger directives:** `get_prompt_context()` distinguishes sharp pushback (`irritation < 50`) from full Project Capricorn venom (`irritation >= 50` or `trust < 0`).

### ⚡ Authentic Capricorn Conflict Voice (`capri/core/prompts.py`)
- **No more passive HR lectures:** replaced "set boundaries" phrasing with Capri's true sharp, willful Project Capricorn gestalt voice and concrete Bad→Good provocation contrasts in both Russian and English prompts.

---

## 📦 Downloads

- **Recommended (All-in-One, includes `.NET 10 Desktop Runtime`):** `Capri-Win-v0.5.3-sc-Setup.exe` · `Capri-Win-v0.5.3-sc-Portable.zip`
- **Framework-Dependent (smaller, requires `.NET 10 Desktop Runtime`):** `Capri-Win-v0.5.3-fd-Setup.exe` · `Capri-Win-v0.5.3-fd-Portable.zip`
- **Checksums:** `SHA256SUMS-v0.5.3.txt`

> [!NOTE]
> `v0.5.3` binaries are currently unsigned. Verify your download against `SHA256SUMS-v0.5.3.txt` using `Get-FileHash <file> -Algorithm SHA256`.

---

## ✅ Verification
- **Python Brain (`capri`):** **137/137** tests passed
- **.NET 10 WPF (`Capri.Desktop`):** `Release` build 0 warnings / 0 errors · **33/33** tests passed
- **Rust (`capri-avatar-win`):** `cargo clippy --locked --all-targets -- -D warnings` clean · **17/17** tests passed
