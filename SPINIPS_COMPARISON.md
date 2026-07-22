# eql-tooltip vs. spinips/loremaster — OCR + wiki-lookup comparison

Analysis captured 2026-07-22. Compares how **this repo** (`EqWikiOverlay`, C#/WPF) and
**[itsspin/spinips](https://github.com/itsspin/spinips)** (Python/Tk) each do EQ-tooltip OCR and
eqlwiki lookups. They're independent implementations of the same idea; this doc records the design
differences and the ideas worth borrowing (including a candidate third PR for the author).

## The other project

- Repo: https://github.com/itsspin/spinips — described as "An EverQuest Legends UI Overhaul." Most
  of it is an EQ UI **skin** (`.ini`/`.tga`/`.xml`). The relevant part is `loremaster/` — a
  Python/Tk companion that mirrors what eql-tooltip does.
- Relevant files:
  - `loremaster/hover_ocr.py` — on-demand cursor-ROI capture + OCR.
  - `loremaster/wiki_overlay.py` — eqlwiki client, item-name extraction, cache, background worker.
  - `loremaster/log_ingest.py` — generic EQ log-file watcher (for its broader encounter/combat
    features; **not** used for item lookup).
  - `loremaster/loremaster.py` — Tk app glue.

## Convergent design (both do this)

Reassuring overlap — both landed here independently:
- External, **non-invasive**; never read/inject `eqgame` memory.
- **Windows.Media.Ocr** as the engine; GDI `BitBlt` (SRCCOPY|CAPTUREBLT) capture.
- Target **eqlwiki.com** MediaWiki Action API.
- Strip the `+N` upgrade suffix to resolve to the base item page.
- Filter the same OCR noise: class-code lists (`SHM BST BER`), slot/stat labels, UI chrome.
- **Foreground-gate on `eqgame`** — spinips verifies the foreground PID's image name is
  `eqgame.exe` before every capture. This is exactly our PR #2 (`GameProcessName`), so our fix
  matches what a sibling tool considers necessary.

## OCR comparison

| | eql-tooltip (this repo) | spinips/loremaster |
|---|---|---|
| Capture | Desktop-DC `BitBlt`; **two passes** (tight 460×340 below-right; wide 820×780 fallback) | ctypes `CreateDIBSection`+`BitBlt`; **one** 960×720 ROI centered on cursor |
| OCR engine | Windows.Media.Ocr **in-process** (WinRT interop in C#) | Windows.Media.Ocr **out-of-process** — spawns hidden `powershell.exe` per scan, hands it a frozen BMP, parses JSON lines back |
| Image prep | Upscale 2–4× + **max-channel grayscale/contrast** (our green-title fix) | Upscale 2× (Fant); no contrast/grayscale step |
| Candidate pick | Heuristic score → returns **one** name; recovers garble later via wiki search | `rank_item_candidates` → returns **up to 4** ranked candidates; tries each |
| Hardening | busy-guard; simple | blank/uniform-frame rejection (luminance range), DPI-aware capture (`SetThreadDpiAwarenessContext`), bounded+cancellable worker queue, stale temp-dir cleanup |

Key fork: **in-process (us) vs out-of-process PowerShell (them)**. Ours is faster/simpler; theirs
isolates OCR crashes and avoids linking WinRT into Python, at the cost of a PowerShell launch/scan.

## Wiki-lookup comparison

**eql-tooltip is search-first; spinips is exact-page-first.**

- **Ours** (`EqlWikiProvider.LookupAsync`): `list=search` (8 hits) → pick closest by **normalized
  edit distance** → fetch **rendered HTML** (`action=parse&prop=text`) → scrape acquisition
  sections from `<h2 id>` headings. We *lean on search* to absorb OCR errors.
- **Theirs** (`WikiClient.fetch`): `action=parse&page=<name>&prop=wikitext` **directly**, then parse
  the raw **`{{Itempage}}` template parameters** (`itemname`, `statsblock`, `dropsfrom`, `soldby`,
  `relatedquests`, `playercrafted`, `tradeskillrecipes`, …). On a miss, `generator=search` gives
  fuzzy **suggestions**. It *leans on multiple exact candidates* instead of search.

### Two findings that fall out of this

1. **Section data lives in the wikitext template params.** Our `EqlWikiProvider` comment says *"the
   raw wikitext does not contain them — the rendered HTML does,"* so we fetch+scrape rendered HTML.
   spinips reads the very same sections straight from `|dropsfrom=`, `|soldby=`, etc. in the
   wikitext (`_template_parameters` + `parse_item_payload`). If that holds, **we're doing it the
   more brittle way** (HTML scraping breaks if the wiki skin/markup changes). Reading Itempage
   params would be simpler, more robust, and also yields the stats block for free.
   → **Verify against a live eqlwiki page, and if confirmed, this is a clean third PR.**

2. **Non-OCR input paths.** spinips also accepts item names from the **clipboard**: EQ's native
   **item links** (shift-clicked links arrive as `\x12`/DC2-bracketed text — see
   `extract_item_query`) and eqlwiki URLs. That's an OCR-free, exact path we lack; for any
   linkable item it skips OCR entirely and is 100% accurate.

### Other wiki-side differences
- spinips **shows stats** (`statsblock`); we intentionally omit them (EQ already shows them). For a
  future wiki-screenshot feature the stats are the valuable part — noted on the WIP branch.
- Cache: ours is **SQLite + in-memory** (30-day TTL); theirs is **per-item JSON files** with atomic
  writes (`tmp`+`os.replace`), title aliasing, and **stale-on-offline fallback**.
- theirs adds **rate limiting** (min 0.35s between requests), a **request-time budget/deadline**
  (8s), and a **response-size cap** (2 MB). We have none of these.
- theirs is broadly more defensive (bounded queues, cancellation, "latest request wins").

## Ideas worth borrowing

**Into eql-tooltip:**
1. **Read `{{Itempage}}` params from wikitext** instead of scraping rendered HTML (finding #1) —
   simpler, less brittle, gives stats too. *Best candidate for PR #3.*
2. **Clipboard / EQ item-link path** — accurate, OCR-free lookup for linked items.
3. **Multi-candidate lookup** — try top-N OCR reads, cache-first, first hit wins (vs our single pick).
4. Minor hardening: request rate-limit + response-size cap on the HTTP client.

**Into spinips (if we ever contribute back):**
- Our **grayscale/contrast prep** — their green titles likely suffer the same `Cloth`→`Clot)` drop
  we fixed in PR #1.
- Our **flags-anchor** Description-window title picker (name = line directly above `No Trade`).

## Action items / next session

- [ ] **Verify finding #1**: does `action=parse&page=<item>&prop=wikitext` on eqlwiki return an
      `{{Itempage}}` with `dropsfrom`/`soldby`/etc. params? If yes → open **PR #3**: switch section
      extraction from HTML-scraping to template-param parsing (general, small, clean; fits the
      "improvements for the author" pattern of PRs #1/#2).
- [ ] Consider the clipboard EQ-item-link path as a follow-up feature (OCR-free lookups).

## Source anchors (spinips, as of 2026-07-22)
- OCR pick heuristics: `hover_ocr.py` → `_candidate_score`, `rank_item_candidates`.
- Capture + eqgame verification: `hover_ocr.py` → `capture_hovered_tooltip`, `_process_image_name`.
- Out-of-process OCR: `hover_ocr.py` → `_powershell_script`, `scan_hovered_tooltip`.
- Wiki client / wikitext params: `wiki_overlay.py` → `WikiClient.fetch`, `_template_parameters`,
  `parse_item_payload`, `extract_item_query` (item-link/URL parsing).
