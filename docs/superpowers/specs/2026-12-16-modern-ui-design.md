# Modern, easier-to-use main window (6.5) — short design

**Intent.** The 6.4 window looks like grey 2005 Windows Forms, wastes space (a tall status box, an empty band under the buttons) and the Schedule page scrolls. The main user is the person or IT team setting up store PCs (the app is run from "Retail Deployment Tool"). Store staff mostly need the status and the Skip/Resume links.

**Goals**
- A modern look: a left side menu instead of tabs, white pages, one blue accent colour, flat buttons, more spacing.
- No wasted space: a compact status strip, and the buttons and settings path in one bottom bar.
- A short Schedule page: one time plus 7 day toggles; "Different time per day" expands the existing per-day grid.
- Easier to use:
  - Ctrl+S = Save & apply, F5 = refresh status/WiFi/history, Ctrl+1..7 = pages.
  - Alt+letter on buttons.
  - An AccessibleName on every input.
  - High contrast mode respected.
- Fix: a "&" in status text is shown, not eaten.

**Non-goals.** No new settings, no change to config.ini, setup steps or the command line. No dark mode, no new dependency or framework (stays .NET Framework 4.8 WinForms, one exe).

**Anti-goals.** Anything that hides a setting more than one click away. Anything that only works at 100% scaling. Colour as the only signal: status also has words.

**Approaches considered**
1. Restyle in WinForms (picked): keep every control and its wiring; swap the TabControl for a side list that shows the same TabPages' content panels; restyle.
   - Smallest change; keeps all logic and the DPI helper S().
2. Rewrite in WPF or WinUI: real Windows 11 look, but rewrites the whole 1200-line window; WinUI needs extra runtimes on every store PC.
3. Only owner-draw the existing tabs: cheap, but it doesn't fix the layout problems.

**How (decided)**
- **Side menu:** a ListBox drawn by the app. Selecting an item shows that page's panel. The existing lazy loading of History and Demo stays.
- **Schedule:**
  - Simple mode: one time picker and 7 day check buttons.
  - Simple mode is shown when all ticked days share one time. Otherwise the per-day grid opens automatically.
  - Both modes write the same day times.
- **Busy state:** SetBusy also disables the side-menu-triggered actions it disabled before (the button list is unchanged).
- **High contrast:** when SystemInformation.HighContrast is on, no custom colours are set.

**Left to the builder.** Exact colours and spacing, menu row height (at least 36 px at 100%), icons (text glyphs from Segoe MDL2/Fluent if present, else none).

**Not verifiable here.** Built on Linux. The look and layout can only be checked on Windows by the user.
