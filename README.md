# Gboard Autocorrect for Windows

A lightweight, zero-dependency Windows desktop system-wide autocorrect utility inspired by Google's Gboard (`GboardAutocorrect.exe`). Compiles directly with the built-in Windows .NET Framework 4.x C# compiler (`csc.exe`).

## Features

- **System-Wide Autocorrect**: Automatically fixes typos when you press `Space`, `.`, `,`, `!`, `?`, `;`, `:`, or `Enter` across any Windows application.
- **Gboard Hybrid Correction Engine**:
  - Combines **QWERTY physical key-proximity Damerau-Levenshtein scoring** (`gppd` → `good`, `helo` → `hello`, `teh` → `the`),
  - A built-in **high-frequency English dictionary & contraction table** (`dont` → `don't`, `im` → `I'm`, `cant` → `can't`, `youre` → `you're`), and
  - The native **Windows SpellChecker COM API (`MsSpellCheckingFacility`)** for full vocabulary validation so valid uncommon words (and CamelCase / URLs / emails / numbers) are left untouched.
- **Floating Gboard Suggestion Strip**:
  - Non-activating (`WS_EX_NOACTIVATE`) Material You pill bar that appears near the text caret (or pinned screen position) without stealing focus.
  - Shows 3 chips (`[ "typed" | Best Fix | Alternative ]`); click any chip to apply it immediately, or click the quoted typed word to add it to your Personal Dictionary.
- **Backspace-to-Undo (Just Like Gboard)**:
  - Pressing `Backspace` right after an autocorrection reverts the word back to your original typing and remembers not to re-correct it during that session.
- **Global Hotkey & System Tray**:
  - Press `Ctrl + Alt + G` anywhere to toggle Active/Paused.
  - Closing the dashboard minimizes cleanly to the System Tray.
- **Customization Tabs**:
  - **Live Sandbox**: Test typing typos directly inside the dashboard.
  - **Personal Dictionary**: Add/remove custom words and names.
  - **Text Shortcuts**: Expand snippets like `omw` → `On my way!`, `brb` → `Be right back`.
  - **Excluded Apps**: Automatically pause autocorrect inside terminals or IDEs (`cmd`, `powershell`, `WindowsTerminal`, `Code`, etc.).
- **Setup & Uninstall Screens**:
  - Run `GboardAutocorrectSetup.exe` (self-contained installer with `GboardAutocorrect.exe` embedded) to install to `%LOCALAPPDATA%\GboardAutocorrect`, create Desktop & Start Menu shortcuts, register Windows Installed Apps uninstall entry, or repair/uninstall.
  - Or run `GboardAutocorrect.exe --uninstall` / click **Setup / Uninstall...** inside the Dashboard or Tray menu.
- **Persistent Settings**: Saved to `%APPDATA%\GboardAutocorrect\`.

## Build from Source

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```
