# KURO Lyrics — Claude Code development context

## Project
KURO is a Windows Rainmeter + Spotify desktop music suite with Vietnamese Unicode lyrics, karaoke word highlighting, optional player/audio visualizer, configurable skins and a GitHub Release updater. Designed for minimal monochrome Japanese aesthetics and moderate laptop hardware.

## Repository state
GitHub repository: `tnphongdayy/KURO-Lyrics`. Stable updater packages are published in **GitHub Releases**, not merely as commits. The latest confirmed release is v3.1.4. The source bundle is separate from release artifacts; if `studio/`, `auto/`, `updater/` are not yet in this checkout, ask the project owner to import the prepared KURO_ClaudeCode_Source.zip before attempting to edit or test code. Do not guess missing sources.

## Architecture (when source is imported)
- `studio/skin/Pure.ini` / `studio/skin/Player/Player.ini`: Rainmeter UI.
- `studio/skin/@Resources/Engine.lua`: Spotify lyrics coordination and rendering.
- `studio/skin/@Resources/{Karaoke,Layout,Player,Studio,Profile}.lua`: word timings, detached window, music UI, profiles.
- `studio/skin/Settings/Menu.ini` and `Menu.lua`: settings GUI.
- `studio/skin/@Resources/{WordFetch,Palette}.ps1`: word timing/album artwork helpers.
- `studio/Install-Visual.ps1`: backup-aware upgrade/restore; `studio/validation/` tests.
- `auto/components/kuro-bridge.js`, `BridgeHost.ps1`, `Start-Kuro.ps1`: Spicetify publisher, local listener and background automation. `auto/tests/` contains bridge tests.
- `updater/KURO_Updater.cmd`: single hybrid **Windows Batch + embedded PowerShell 5.1 WinForms** updater. It queries Releases/latest, validates the release SHA-256 and package checksums, asks approval, and calls installer/rollback.
- `legacy/v16/`: old experimental bridge. Never deploy over the newer auto system.

## Safety and compatibility
1. This is a **public repository**. Never commit live Spotify tokens, local pairing secrets, `current.json`, logs, custom LRC files, user settings/cache or machine-specific private paths.
2. Preserve file encoding. Rainmeter Lua/native INI scripts use **UTF-16 LE BOM** where required; other Lua/PowerShell modules have per-file encoding requirements. Inspect `studio/Install-Visual.ps1` instead of converting everything to UTF-8. Keep Vietnamese diacritics intact.
3. The Spotify bridge is a loopback listener with a random secret; never expose it publicly or log pairing credentials.
4. Distinguish word-level timing data from estimated karaoke progression. Correctly handle pause, seek, per-track offsets and fast track changes.
5. On track changes, verify identity (Spotify track ID, title, artist), reject stale lyrics, prevent infinite loading and show useful error states.
6. Lyrics must be draggable separately from the player, remember coordinates and stay visible after refresh. Don't reset personal positions silently.
7. Keep existing features (automatic Spotify startup, visualizer, music controls, settings, rollback) functioning during patches.
8. Each updater Release must contain **exactly one `KURO_*.zip` asset**, a valid SHA-256 digest and a supported installer layout. Commits to main alone do not update end users.
9. Favor small, tested changes. Run relevant tests and preserve the ability to rollback. State clearly when Windows/Rainmeter integration cannot be tested.

## Development and verification
- Use Python `studio/validation/test_*.py` and inspect test harness dependencies before running.
- Run Node `auto/tests/publisher.test.cjs` when changing the Spotify extension; inspect PowerShell tests under `auto/tests/`.
- Validate PowerShell 5.1 syntax, Unicode encoding, ZIP structure and SHA-256.
- Confirm Rainmeter behavior on Windows for startup, next track, pause/seek, karaoke sync, draggable layout and no-stuck-loading states.
- Coordinate versions and verify `https://api.github.com/repos/tnphongdayy/KURO-Lyrics/releases/latest` after publishing. Don't say a release is live until verified.

## Interaction
Communicate with the project owner in Vietnamese. Ask before destructive edits, new installs on their laptop or publishing an untested release. Preserve the clean monochrome/music aesthetic.
