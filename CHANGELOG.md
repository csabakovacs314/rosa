# Changelog

## 0.5.0 (23 Nov 2026): the whole improvement backlog

Finding where photos were taken
- Place photos on the map by hand: Place on map, then one click (several photos at once too). Saved as
  "placed by hand"; Move, Clear and Ctrl+Z undo.
- Find locations (Ctrl+L): positions from a location history at the time each photo was taken. Reads GPX,
  Google Takeout Records.json and Semantic Location History, and the Timeline.json that Google Maps exports on
  Android and iPhone. Or uses photos in the library taken at about the same time. Each proposal shows the place,
  how far apart in time and a confidence in percent; below 55 % it is not ticked.
- Offline place names for every located photo ("Cork, Ireland", "12 km from Cork, Ireland"), from GeoNames,
  bundled with the app. In the list, details, map card, search, Excel and PDF.

Looking at many photos
- Grid view with pictures (Ctrl+2; Map is now Ctrl+3).
- Select several photos (Ctrl or Shift click, Ctrl+A) and mark reviewed, check again, place, find locations,
  export, make a PDF or copies, or remove them together.
- Remove has Undo (message bar button or Ctrl+Z) instead of a confirmation question.
- Date filter: a bar per month; click a month, then another for a range.
- Folders section in the filters; Hide screenshots and graphics everywhere with one tick.
- Source labels: camera or phone, messenger and social copies (WhatsApp, Telegram, Messenger, Facebook,
  Signal and similar file names, or a camera-less JPEG at quality 85 or lower), downloads, screenshots.

Evidence
- Similar files: a perceptual hash finds edited, resized or re-saved copies of the same picture
  (screenshots are left out). "Has similar copies" filter and a side-by-side view in the inspector.
- PDF report (Ctrl+P): the photo, its error level image, SHA-256, capture data, location and every check.
- Copies without location for sharing: JPEG picture data unchanged, GPS emptied, camera data kept;
  HEIC converted to JPEG the same way. Originals are never changed.
- Every check has a "?" with a plain explanation of what it looks at and its limits.

Map
- Street, terrain (OpenTopoMap) and satellite (Sentinel-2 cloudless) maps.
- Route by day: lines from photo to photo in the order they were taken, a colour per day.
- The direction the camera faced, as a wedge, when the photo records it.
- Keyboard: arrows move, + and - zoom, Home fits all, Page Down / Page Up go from pin to pin, Enter inspects.

Window
- Settings (Ctrl+,): light, dark or the Windows setting; watched folders; hide screenshots.
- Watched folders: new photos are added while the app runs, and missed ones when it starts.
- One window per library: Send to (installer option), a second start or files dropped on the exe go to
  the open window.
- Narrow windows: the filters fold behind a button and the command bar shows icons.
- First-run tour (F1 shows it again).
- Libraries from 0.4.0 are upgraded in the background (place names, source labels, similar files);
  the checks themselves only run again when you choose Check again.
- `--evaluate-library` measures the pixel checks on your own photos, labelled by their metadata (counts only).
- 130 core tests and 43 UI tests.

## 0.4.0 (23 Nov 2026): usability fixes from real use

Fixed
- Map card: the previous / next buttons stayed disabled when a group opened at its first photo
  (the buttons were never told to re-check). Test now checks that the buttons are enabled, not just that they work.
- Map card: an unpinned card closes when zooming regroups the pins (it could show a group that no longer existed).
- Library menu: every entry opens its list, also from the map and also when the entry was already selected.
- Dates in check texts no longer depend on Windows regional settings ("Sep", not "Sept").

Changed
- List / Map switch moved to the right of the list header, above the content it controls:
  larger tabs with icon, label and count, the active one solid blue with white text.
- New result "Screenshot or graphic" (PNG, WebP, GIF, BMP or a screenshot file name, without camera data)
  instead of "Metadata removed". Engine 0.3: the app offers Check again for older results.
- Library menu has a second section, Source: Camera photos, Screenshots and graphics, No camera data.

Added
- Map: a note with the number of photos in the list that have no location, and a Show them button.
- Map: the GPS accuracy of the selected photo as a circle, when the camera recorded it and it is visible at that zoom.
- Map card (pinned): Show in list.
- Import and Check again show the time left.
- The app remembers window size and position, List or Map, the library entry and the last export folder.
- Files or folders passed on the command line (or dropped onto PhotoLocator.exe) are added at start.
- 86 core tests and 26 UI tests.

## 0.3.0 (22 Nov 2026): Phase 2, all 12 checks, inspector, map photo card

- Six new checks (engine 0.2):
  A04 embedded preview vs photo, A05 compression signature, A06 double compression,
  A07 pasted-in area (JPEG block grid), A08 recorded size vs actual size, A11 Content Credentials (read, not verified).
- Verdict rule: one warning from a structure or pixel check now gives Inconclusive
  (time warnings A02/A03 still need two).
- Measured on a synthetic corpus of 140 photos: 0 % false alarms on originals, every edit type caught
  (docs/evaluation.md). tools/make_corpus.py and PhotoLocator.exe --evaluate reproduce it.
- Evidence inspector (double-click a row, Inspect, or Ctrl+I): photo, error level image and embedded
  preview vs photo, every check with its ID, metadata. Page Up/Down or Alt+Left/Right to move, Esc to go back.
- Map photo card: hover a pin to see the photo, date taken, camera, lens, place and check result;
  it disappears when the pointer leaves. Click the pin to keep it open (Inspect, Open photo).
  Close with x, Esc or a click on empty map. Groups page through their photos. Meets WCAG 2.2 SC 1.4.13.
- Check again: re-runs all checks on the photos in the list; photos checked by an older engine are
  offered a re-check when the app starts. Moved or changed files keep their old results and are reported.
- Import checks up to 4 photos at once.
- JPEG structure reader (pure .NET, ready for Android): quantization tables, libjpeg quality estimate,
  Photoshop/Adobe segments, embedded preview position, C2PA block.
- Fixed before release: pixel views were not released, which left ImageMagick temporary files behind
  on large imports. Regression test added.
- 81 core tests and 17 UI tests.

## 0.2.0 (22 Nov 2026): Phase 1, previews, map groups, installer

- Photo previews: a thumbnail in every list row and a large preview in the details pane.
  Works for JPEG, HEIC, PNG, WebP, TIFF and raw files (Magick.NET), turned the right way up
  using the EXIF orientation. Copies are cached in %LOCALAPPDATA%\PhotoLocator\thumbs by SHA-256.
  Each file is read only with the decoder for its extension (no content sniffing) and with size limits.
- Open photo (Ctrl+Enter or double-click a row) and Show in folder.
- Map groups: nearby pins merge into a numbered pin; click it to zoom in. Photos on the same spot
  stay grouped and the first one is selected. Amber ring: a photo in the group has edit signs.
  Blue ring: the selected photo is in the group.
- Windows installer (Inno Setup): per-user, no admin rights, Start menu shortcut, optional desktop
  shortcut. Uninstalling keeps the library.
- BUILD.bat runs all tests and builds the installer when Inno Setup 6 is installed.
- Two new samples: a photo with an EXIF rotation flag and a second shot on the same spot.
- 57 core tests and 11 UI tests.

## 0.1.0 (22 Nov 2026): Phase 0 prototype

First working Windows build.

- Add photos, a folder (with subfolders) or drag and drop them onto the window.
- Reads camera, time and GPS data (JPEG, HEIC, PNG, WebP, TIFF, common raw formats) with MetadataExtractor.
- Every file gets a SHA-256 hash; the same photo is never added twice. Originals are only read, never changed.
- Six authenticity checks (A01, A02, A03, A09, A10, A12) and a verdict:
  No edit signs, Edit signs found, Inconclusive, Metadata removed.
- Local SQLite library (%LOCALAPPDATA%\PhotoLocator\library.db, or portable mode).
- Explorer layout: filters (All, With location, No location, Needs attention), sortable list, details pane.
- Map view with OpenStreetMap tiles (cached on disk), coloured pins, click a pin to select the photo.
- Excel export of the current list: Photos, Checks and Summary sheets, optional without location columns.
- Keyboard: Ctrl+O, Ctrl+Shift+O, Ctrl+E, Ctrl+F, Ctrl+1, Ctrl+2, Ctrl+M, Ctrl+R, Esc.
- 49 core tests and 2 UI smoke tests on 12 synthetic sample photos.
