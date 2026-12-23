# LeLo

A lightweight, native Windows desktop app that fetches the latest release assets from any public GitHub repository, prioritizes the best build for your Windows architecture, and opens direct download links in your default browser.

Official repository: **https://github.com/tombytee-lab/LeLo-Lab**

## Features

- **Universal GitHub Repo Input** — Accepts full URLs (`https://github.com/owner/repo`), release links, SSH URLs, or `owner/repo` shorthand.
- **Smart Windows Detection & Priority** — Automatically detects Windows version and CPU architecture (`x64`, `ARM64`, `x86`) and orders assets clearly:
  1. **1st Priority:** Installer (`.msi`, `.msix`, `.exe` setup/installer)
  2. **2nd Priority:** Portable (`.exe` portable / `.zip` / `.7z`)
  3. **Fallback List:** All remaining assets with quick filters (`All`, `Windows only`, `Hide checksums`).
- **Direct Browser Downloads** — Clicking any download opens the direct GitHub download URL in your default browser (no built-in download manager, progress bar, or pause/resume).
- **Non-Blocking Auto-Update System (from `v0.1`)**:
  - Checks `tombytee-lab/LeLo-Lab` in the background on startup without blocking the main fetcher.
  - Automatically downloads the matching update (installer or portable) when a newer release tag is found.
  - Converts **Check for Updates** → **Install Update** once downloaded.
  - Installs automatically on clicking **Install Update** (with relaunch) or silently when closing LeLo.
  - Shows a **"You are updated"** confirmation banner on the next launch after updating.
- **Clear Error Messaging** — Friendly, actionable diagnostics for invalid inputs, private or missing repos, repos with no releases or only pre-releases (including the initial bootstrap state), and GitHub API rate limits (with reset time).

## Tech Stack

- **Runtime & UI:** C# / .NET 8 WPF (modern Fluent dark UI, zero external runtime dependencies)
- **Core Library:** `LeLo.Core` (`net8.0`) — URL parser, version comparer, OS/architecture detector, asset classifier, GitHub API client, and auto-updater
- **Installer:** Inno Setup (`installer/LeLo.iss`) — per-user install by default so silent auto-updates work smoothly without UAC prompts
- **Portable:** Single-file self-contained `win-x64` executable
- **Tests:** xUnit (`tests/LeLo.Core.Tests`)

## Automatic CI/CD Releases

Every commit/push to `main` (or manual `v*` tag push) triggers [`.github/workflows/release.yml`](.github/workflows/release.yml), which automatically:

1. Computes the next release tag from existing git tags via `scripts/compute_version.py` (`v0.1` → `v0.2` → … or uses a pushed tag like `v2`, `v3` verbatim).
2. Runs unit tests.
3. Builds both:
   - `LeLo-<tag>-win-x64-setup.exe` (Windows installer)
   - `LeLo-<tag>-win-x64-portable.exe` (single-file portable app)
4. Publishes a GitHub Release with the exact matching tag and title (`LeLo <tag>`), embedding that same tag directly into the compiled binaries so app version and GitHub release tag stay automatically synced with zero manual version bumping.

## Project Structure

```
src/
  LeLo.Core/         # Pure .NET 8 business logic & GitHub/update services
  LeLo.App/          # Windows WPF desktop UI
tests/
  LeLo.Core.Tests/   # xUnit tests
installer/
  LeLo.iss           # Inno Setup installer definition
scripts/
  compute_version.py # Automatic tag & version calculation for CI
  generate_icon.py   # Multi-resolution Windows icon generator
assets/
  lelo.ico           # App icon (16px–256px)
  lelo-logo.svg      # Vector mark
```
