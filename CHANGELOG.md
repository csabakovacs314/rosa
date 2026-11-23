# Changelog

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
