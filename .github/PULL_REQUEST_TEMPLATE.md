## Summary

- What changed and why?

## Verification

- [ ] `$env:QT_QPA_PLATFORM="offscreen"; .\.venv\Scripts\python.exe -m pytest tests -q` passes
- [ ] `git diff --check` is clean
- [ ] No secrets, `.env` values, or personal `C:\Users\<user>` paths introduced
- [ ] Windows 11 native conventions preserved (no legacy Linux/Wayland/PipeWire dependencies)
- [ ] Documentation updated (`README.md`, `README.ru.md`, or `CHANGELOG.md` if user-facing)
