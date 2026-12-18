# ⚡ Capri for Windows 11 — v0.4.2

**Original Capri 2D digital-construct avatar**, live cursor-tracking visor eyes, Live2D-style limb animation, and redesigned Cyberdeck tool pills and approval modal.

## What's New (English)

### Original Capri 2D Avatar & Live Animations
- **Brand-new original `capri-win` model (`capri/assets/sprites_v2/`):** independent digital-construct design (`230×368` silhouette on a `316×450` canvas) with electric-violet offset rim, luminous hair-crown sparkle, and zero-G levitating leg shards.
- **Live2D-style 2-joint limb rigging:** organic breathing & arm motion in `idle`, a dedicated 16-frame swinging `drag` loop while carried, dangling legs in `perch` / `perch_music` seated flush on window titlebars, plus `dance`, `sleep`, and `glitch`.
- **Live cursor-tracking visor eyes:** glowing cyan pupils in the native Rust Win32 renderer track the mouse smoothly, perform natural autonomous glances and blinks, and stay crisp and open while speaking.
- **Animation & physics fixes:** monotonic `anim_time: f64` removes breathing wrap snap-backs, perched glitches now happen in-place while seated, ground aura is centered under symmetric feet, drag tilt is poll-rate-independent (60..1000 Hz), and custom user drop-in PNGs cleanly override bundled `poses.json`.

### Cyberdeck UI, Tool Pills & Approval Dialog
- **Redesigned frameless cyberpunk `ApprovalDialog`:** dark Crimson Graphite styling, clear command/argument view, `Enter` / `Esc` hotkeys, non-applicable `Allow Session` hidden for shell/write/kill/destructive tools, and an explicit callout explaining `TRUSTED` mode security confirmation.
- **Compact collapsible tool pills in chronological order:** merged start + result boxes into a single expandable pill rendered strictly *before* Capri's reply.
- **Sidebar & prompt polish:** fixed left chat list right-edge clipping with clean ellipsis truncation, updated prompt instructions to use `capri_self_control` directly for poses, and hardened Named Pipe E2E retries in CI.

## Downloads

- **Recommended (all-in-one, zero prerequisites):** **`Capri-Win-v0.4.2-sc-Setup.exe`** or **`Capri-Win-v0.4.2-sc-Portable.zip`**
- **Lightweight (requires `.NET 10 Desktop Runtime x64`):** **`Capri-Win-v0.4.2-fd-Setup.exe`** or **`Capri-Win-v0.4.2-fd-Portable.zip`**
- Verify SHA-256 checksums against **`SHA256SUMS-v0.4.2.txt`**.

---

## Что нового (Русский)

### Оригинальная 2D-модель Капри и живые анимации
- **Собственная модель Капри (`capri/assets/sprites_v2/`):** новый дизайн цифрового конструкта (`230×368` на холсте `316×450`) с электро-фиолетовым смещением контура, мерцающей кроной волос и независимо левитирующими осколками у ног.
- **2D-риггинг конечностей в стиле Live2D:** плавное дыхание и движение рук в `idle`, отдельный 16-кадровый цикл `drag` при перетаскивании, качающиеся ноги в `perch` / `perch_music` на заголовках окон, а также `dance`, `sleep` и `glitch`.
- **Живые глаза визора:** светящиеся циановые зрачки в нативном Rust Win32-рендерере плавно следят за курсором, естественно моргают и делают микровзгляды, оставаясь открытыми и чёткими во время речи.
- **Исправления анимаций и физики:** монотонный `anim_time: f64` убрал резкий сброс дыхания каждые ~2.2 сек, глитч на окне происходит прямо сидя, аура отцентрирована, наклон при перетаскивании не зависит от герцовки мыши, а кастомные PNG пользователя корректно перекрывают встроенный `poses.json`.

### Cyberdeck, карточки инструментов и окно подтверждений
- **Обновлённое безрамочное окно `ApprovalDialog`:** киберпанк-стиль Crimson Graphite, читабельный блок команды и аргументов, `Enter` / `Esc`, скрытие неактуальной кнопки «На сессию» для `run_bash`/записи/опасных действий и понятное пояснение подтверждений в режиме `TRUSTED`.
- **Компактные сворачиваемые плашки инструментов:** старт и результат объединены в одну аккуратную плашку строго *перед* ответом Капри.
- **Полировка панели чатов и стабильность:** устранено обрезание названий чатов справа в левом списке, Капри вызывает `capri_self_control` напрямую для смены поз без лишних поисков в shell, а CI Named Pipe E2E тест защищён от гонки старта.

### Какой файл скачать
- **Для большинства пользователей (рекомендуется):** **`Capri-Win-v0.4.2-sc-Setup.exe`** или **`Capri-Win-v0.4.2-sc-Portable.zip`**.
- **Облегчённая сборка (требуется `.NET 10 Desktop Runtime x64`):** **`Capri-Win-v0.4.2-fd-Setup.exe`** или **`Capri-Win-v0.4.2-fd-Portable.zip`**.
- Контрольные суммы — в **`SHA256SUMS-v0.4.2.txt`**.
