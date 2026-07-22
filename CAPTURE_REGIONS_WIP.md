# WIP: Dynamic capture regions → wiki screenshots

Working notes for this branch (`feature/dynamic-capture-regions`). Read this first if you're
picking the work back up — it's the "where we left off" map.

## TL;DR status

- **Live capture-regions overlay (OCR text-extent): WORKS well.** This is the good, reliable piece.
- **Pixel-based panel detector: works on clean backgrounds, fragile on overlapping dark windows.**
  Superseded by the OCR approach; kept for reference.
- **Wiki-screenshot feature (the actual goal): NOT STARTED.** Design is below.
- `dotnet test` is green on this branch (72 tests).

## Relationship to `main` / the PRs

This branch is a **snapshot of all local exploration**. Two finished, general parts were split out
into focused PRs and are **not** what this branch is about:

- **PR #1 — Improve OCR item-name recognition** (boilerplate filter, short-name rescue, flags-anchor
  Description titles, green-title `Cloth`→`Clot)` fix, max-channel grayscale, no-structure guard).
- **PR #2 — Hotkey foreground gate** (`GameProcessName`, only fire when `eqgame` is focused).

Those commits are also present here (this branch predates the split). **When resuming:** start a fresh
branch from the latest `main` (after the PRs land) and bring over just the capture-regions files
below, rather than continuing this exact branch — that avoids re-proposing the already-merged work.

## What's on this branch (the WIP parts)

### 1. Live capture-regions overlay — `EqWikiOverlay/Ui/RegionOverlayWindow.cs`  ✅ works
- Tray toggle **"Show capture regions"** (wired in `TrayIcon.cs` + `App.xaml.cs`
  `ToggleRegionOverlay`). Transparent, click-through (`WS_EX_TRANSPARENT`), excluded from screen
  capture (`WDA_EXCLUDEFROMCAPTURE`) so it never pollutes a real OCR read.
- **Final approach (reliable):** every ~150 ms it captures the area **below-right of the cursor**
  (where a hovered tooltip/Description window opens), OCRs it, and draws a gold box around the
  **bounding box of the tooltip's TEXT** (`TooltipReader.TextExtent`), stopping at the first large
  vertical gap so the chat/inventory windows below are excluded. Label shows the read name + size.
- **Why text and not pixels:** the text extent is immune to overlapping dark windows — it bounds
  where the text is, not where the dark background is. This was the key lesson (see history).
- Cost: OCRs each tick (~5–6 fps). Fine for a toggled tuning tool; would need throttle/debounce if
  ever made always-on.

### 2. Pixel panel detector — `EqWikiOverlay/Core/PanelDetector.cs`  ⚠️ fragile
- Finds EQ's dark tooltip panel: largest connected dark component → bounding box, plus a
  `TrimToTopBlock` step that cuts at the first vertical gap (drops chat panels connected below).
- **Works** when the tooltip is on a bright/isolated background; **over-grabs** when it directly
  abuts another dark window with no game-world gap between them (no border to stop at).
- Currently also wired into the **tight-pass capture crop** in `TooltipReader.ReadAtAsync`
  (`CropToPanel`). Safe (falls back to full region), marginal benefit. **Decision pending:** likely
  drop this in favor of text-extent bounds everywhere.

### 3. Supporting OCR plumbing (only needed by the overlay)
- `OcrService.ReadLinesAsync` now returns line boxes in **original captured-image pixels** (divides
  by the upscale factor) and includes each line's right edge (`OcrLine.Right`).
- `TooltipReader.TextExtent(lines, padding)` — the text-cluster bounding box.
- `ocrdebug` flag file may now contain a **target directory** for dumps (see `MaybeDump`). Local
  debug convenience; `debug-captures/` is gitignored on this branch.

## How to see it

Build/run the app (net10 self-contained publish, or `dotnet run --project EqWikiOverlay`), then
tray → **Show capture regions**, and hover items in EQ. To capture OCR dumps for analysis, create an
`ocrdebug` file in `%AppData%\EqWikiOverlay` (optionally put a folder path inside it).

## Next: the wiki-screenshot feature (Phase C) — not started

Goal the user is excited about: use the tool to contribute clean item/spell tooltips to eqlwiki.

1. **"Capture for wiki" action** (tray item and/or a second hotkey). On a successful lookup, save to
   a folder:
   - a clean screenshot **cropped to the OCR text extent** (`TextExtent`), named
     `<ResolvedItemName>.png` — background-independent, so it works over any UI.
   - the **full stat text** (the stats the overlay intentionally hides — that's the wiki-valuable
     part). OCR the whole tooltip, don't filter to acquisition sections here.
2. **Review-then-upload** first (save locally, user eyeballs). Later: optional MediaWiki
   `action=upload` using the user's own wiki login (same `api.php` the app already talks to);
   de-dupe against pages that already have an image.
3. **Spells:** same machinery on the spell description window. Main new work is spell-name
   resolution against the wiki (items already resolve well).

### Open decisions
- Keep `PanelDetector` or go text-extent everywhere? (Leaning text-extent.)
- Where should captures land / naming collisions for `Large`/`Small` variants and `+N` upgrades.
- Upload automation is a bigger, opt-in step — respect wiki norms; local-save is the safe default.

## History / lessons (why it looks the way it does)
- The static fixed capture boxes are generous-but-blunt; the dynamic detector was the attempt to fix
  that. Pixel-darkness detection kept merging with adjacent dark UI (inventory, chat).
- The reliable signal turned out to be **OCR text** (the OCR debug window "does a really good job"),
  so both the overlay and the future screenshot crop should bound on text, not pixels.
