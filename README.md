# DotBoard

Minimalist infinite whiteboard for Windows — fast, lightweight, single-file `.NET Framework` app with zero external dependencies.

[Русская версия ниже](#dotboard-ru)

## Features

- **Infinite dot-grid canvas** with smooth right-click / Space panning and mouse-wheel zoom
- **High-performance rendering** — tiled dot grid cache, premultiplied `32bppPArgb` images with screen-resolution `HighQualityBicubic` caching, cached vector stroke paths, and viewport frustum culling
- **Multi-page notebooks** — organize topics on separate pages with smooth page-flip animation, rename, duplicate, and delete actions
- **Drawing & diagramming tools** — Select, Hand, Pen, Highlighter, Line, Arrow, Ellipse, Rectangle, Text, Stamps & auto-numbering badges (`1, 2, 3...`), and Eraser
- **Screenshots & images** — paste directly with `Ctrl+V`, drag & drop, or pick from disk
- **Inline text editor** — multiline text with Cyrillic/Unicode support, `Ctrl+A`, `Ctrl+Backspace`, zoom-aware sizing, and automatic line-ending normalization
- **Instant language switcher (`RU` / `EN`)** right in the top-left pill (persisted across restarts)
- **Minimap & return-to-notes button** so you never get lost on the canvas
- **Autosave & export** — background autosave, Undo/Redo (`Ctrl+Z / Ctrl+Y`) per page, export to PNG (with dots or plain white), copy PNG to clipboard, and `.json` save/load
- **Local-only data** — all boards are stored locally in `%LocalAppData%\DotBoard\board.json` (crash logs in `error.log`)

## Keyboard Shortcuts

| Action | Shortcut |
|---|---|
| Insert screenshot | `Ctrl + V` |
| Pan canvas | `Space` / Right Mouse Button |
| Zoom | Mouse wheel |
| Undo / Redo | `Ctrl + Z` / `Ctrl + Y` |
| Flip pages | `Alt + ← / →` or `Ctrl + PageUp / PageDown` |
| New page | `Ctrl + N` |
| Straight line / square / circle | `Shift + drag` |
| Duplicate | `Ctrl + D` |
| Delete | `Del` / `Backspace` |
| Layer up / down | `]` / `[` |
| Fit notes to screen | `Home` |

## Build from Source

Requires Windows with .NET Framework 4.x (included with Windows 10/11).

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

This generates `DotBoard.ico` and compiles a standalone `DotBoard.exe` using `csc.exe`.

## Download

Grab the latest standalone `DotBoard.exe` from the [Releases](../../releases) page.

---

<a name="dotboard-ru"></a>
## DotBoard (RU)

Минималистичный бесконечный вайтборд для Windows — быстрое и лёгкое приложение в одном `.exe` файле без сторонних зависимостей.

### Возможности

- **Бесконечный холст в точку** с плавным перетаскиванием ПКМ / пробелом и масштабированием колёсиком
- **Высокий FPS** — тайловый кэш сетки точек, `32bppPArgb` кэширование картинок под текущий зум (`HighQualityBicubic`), кэшированные пути штрихов и отсечение элементов вне экрана
- **Страницы (листики по темам)** — плавная анимация перелистывания, переименование, дублирование и удаление; у каждой страницы своя камера и своя история отмены
- **Инструменты** — Выделение, Рука, Карандаш, Маркер, Линия, Стрелка, Круг/овал, Прямоугольник, Текст, Знаки и авто-номера (`1, 2, 3...`), Ластик
- **Скриншоты и картинки** — вставка через `Ctrl+V`, перетаскивание мышью (Drag & Drop) или выбор файла
- **Удобный ввод текста** — многострочный текст, кириллица, `Ctrl+A`, `Ctrl+Backspace` и корректный размер шрифта при любом зуме
- **Переключатель языка (`RU` / `EN`)** прямо в левой верхней панели (сохраняется между запусками)
- **Мини-карта** и кнопка возврата к записям, если вы далеко уехали по холсту
- **Автосохранение и экспорт** — фоновое автосохранение в `%LocalAppData%\DotBoard\board.json`, история `Ctrl+Z / Ctrl+Y` для каждой страницы, экспорт в PNG (с точками / чистый белый), копирование PNG в буфер, сохранение и открытие `.json`

### Сборка из исходников

Нужна Windows с .NET Framework 4.x (встроен в Windows 10/11).

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

Скрипт создаст `DotBoard.ico` и соберёт автономный `DotBoard.exe` через `csc.exe`.

### Скачать

Готовый `DotBoard.exe` доступен в разделе [Releases](../../releases).
