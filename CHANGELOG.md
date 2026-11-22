# Changelog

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
