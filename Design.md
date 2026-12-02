# Design System — Nesia Downloader v3 (Yomic Carbon Monochrome Edition)

Windows desktop media downloader for **Instagram**, **TikTok**, **X (Twitter)**, **YouTube Music**, and **YouTube**. Redesigned from the ground up following the architecture and visual language of **Yomic v2**: crisp Carbon Monochrome Light & Antigravity Carbon-Dark themes, zero-CDN offline TypeScript + Modular CSS frontend, and native WPF shell integration.

---

## 1. Architecture Stack

- **Desktop Host:** .NET 8 (`net8.0-windows`) + WPF Native 32px Title Bar (`WindowChrome` + Win32 DWM immersive dark mode & rounded corners).
- **UI Renderer:** Microsoft Edge WebView2 mapped to virtual host `https://app.nesia.local/` (zero external CDN requests, strict CSP).
- **Frontend Language:** Strict TypeScript (`ES2022`) compiled automatically during `dotnet build` via `Microsoft.TypeScript.MSBuild`, paired with Modular Vanilla CSS (`WebUI/styles/tokens.css` + `WebUI/styles/modules/*.css`).
- **IPC Bridge:** Type-safe JSON-RPC (`IPC/BackendIpcController.cs` ↔ `WebUI/ts/bridge.ts`) over `PostWebMessageAsString` with push events for live queue progress, download completion, clipboard link detection, and streaming TikTok profile pagination.
- **Language:** English across all views, labels, tooltips, dialogs, and notifications.

---

## 2. Color Tokens (Carbon Monochrome Light & Antigravity Carbon-Dark)

| Role | Light Mode | Antigravity Carbon-Dark |
|---|---|---|
| Sidebar Surface (`--bg-sidebar`) | `#FAFAFA` | `#0A0A0A` |
| Main Canvas (`--bg-canvas`) | `#FFFFFF` | `#101010` |
| Card / Surface (`--bg-surface`) | `#F4F4F5` | `#161616` |
| Hover Surface (`--bg-surface-alt`) | `#ECECEE` | `#1C1C1C` |
| Primary Accent (`--accent-primary`) | `#18181B` | `#F4F4F5` |
| Accent Hover (`--accent-primary-hover`) | `#27272A` | `#E4E4E7` |
| Primary Ink (`--ink-primary`) | `#09090B` | `#F4F4F5` |
| Secondary Ink (`--ink-secondary`) | `#3F3F46` | `#A1A1AA` |
| Muted Ink (`--ink-muted`) | `#71717A` | `#71717A` |
| Hairline Border (`--border-subtle`) | `#E4E4E7` | `#222222` |
| Success (`--status-success`) | `#15803D` | `#4ADE80` |
| Warning (`--status-amber`) | `#B45309` | `#F59E0B` |
| Error (`--status-rose`) | `#BE123C` | `#FB7185` |

---

## 3. Layout & Interaction Principles

- **Default Window Size:** `1240 x 780 px` (minimum `900 x 580 px`).
- **Collapsible Left Navigation Rail:** `216 px` expanded ↔ `60 px` icon-only (`Ctrl+B`), with Yomic's active indicator pill bounce and bottom-pinned quick theme switcher + Settings.
- **Zero-Flash Startup:** `WebUI/preload-theme.js` applies the persisted Light/Dark/System theme synchronously before first paint, paired with immediate WPF Title Bar & DWM synchronization.
- **In-Place Queue Updates:** Active downloads update progress bars, percentage, speed, and ETA (`tabular-nums`) directly in place without DOM flicker.
- **Tabbed Settings:** Sticky pill tabs (`General`, `Downloads`, `Accounts`, `About`) with Windows 11 / Yomic grouped setting rows.
