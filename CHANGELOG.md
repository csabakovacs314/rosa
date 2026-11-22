# Changelog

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
