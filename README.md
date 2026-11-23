# Photo Location Identifier (PhotoLocator) 0.9.0

Windows app (Android later) that reads where and when photos were taken, checks them for signs
of editing, keeps everything in a local database, shows the photos on a map and exports to Excel.

Idea by Csaba Kovacs. Phase 3.

## Run it

- `PhotoLocator-Setup-0.9.0.exe` installs it for your user only (no admin rights), with an optional "Send to" entry. Uninstall from Windows Settings > Apps.
- `app\PhotoLocator.exe` is the same app as a portable exe (no install, no .NET needed).
- First start: drag the `samples` folder onto the window to try it with the 21 synthetic photos. A short tour explains the window (F1 shows it again).
- Optional AI pack (folder `PhotoLocator-AI-pack`, about 650 MB): Settings > AI pack > Install. Adds search by
  content ("beach at sunset") and a guess of where a photo without GPS was taken. Runs offline on this PC.
- Portable mode: create an empty file `portable.txt` next to the exe. The library then lives in a
  `data` folder beside the exe instead of `%LOCALAPPDATA%\PhotoLocator`.

## Build it yourself

Needs the .NET 10 SDK. Run `BUILD.bat`. It runs the tests and creates:
- `publish\portable\PhotoLocator.exe` (self-contained, about 90 MB)
- `publish\small\PhotoLocator.exe` (needs the .NET 10 runtime)
- `publish\installer\PhotoLocator-Setup-x.y.z.exe` (only when Inno Setup 6 is installed)

To open in Visual Studio or Rider: `PhotoLocator.sln`.

## What it does in 0.9.0

| Area | Status |
|---|---|
| Add photos / folders / drag and drop / Send to / watched folders | Done (Send to and watched folders 0.5.0) |
| Metadata: camera, time, time zone, GPS (lat, lon, altitude, accuracy, direction, GPS time) | Done |
| Formats: JPEG, HEIC, PNG, WebP, TIFF, DNG, CR2, CR3, NEF, ARW, ORF, RW2, RAF | Metadata and previews |
| SHA-256 per file, duplicate detection | Done |
| SQLite library (schema 3); back up, restore, several libraries | Done (backup and libraries 0.8.0) |
| List, grid, filters (library, source, folders, months), search, details | Done (grid, folders, months 0.5.0) |
| Select several photos and act on all of them; undo remove | Done (0.5.0) |
| Map: OpenStreetMap, terrain, satellite; numbered groups; route by day; camera direction | Done (layers, route, direction 0.5.0) |
| Place photos on the map by hand | Done (0.5.0) |
| Locations from Google Timeline (phone export), Google Takeout, GPX or nearby photos | Done (0.5.0) |
| Place names, offline (GeoNames, 160,000 towns) | Done (0.5.0) |
| Source labels: camera, messenger copy, download, screenshot | Done (0.5.0) |
| Similar files: edited or re-saved copies, side by side | Done (0.5.0) |
| Excel export, PDF evidence report, copies without location | Done (PDF and copies 0.5.0) |
| Copies with the location written in, evidence package (zip), map as KMZ/KML/HTML | Done (0.8.0) |
| Rating, favourites, tags, notes, albums, "On this day", stacks of similar copies | Done (0.8.0) |
| Rename files by pattern (date, place, camera, counter), with undo | Done (0.8.0) |
| Large viewer: zoom, 1:1, loupe, rotate, brightness/contrast/channel/equalise for looking | Done (0.8.0) |
| Command palette (Ctrl+K), message history, group and choose list columns | Done (0.8.0) |
| Find a place on the map (offline), favourite places, drag photos without location onto the map | Done (0.8.0) |
| Location history: camera clock offset, track and proposals drawn on the map | Done (0.8.0) |
| Text in pictures (Windows OCR) found by search | Done (0.8.0, Windows 10/11) |
| AI pack: search by content (CLIP), place guess for photos without GPS (GeoCLIP) | Done (0.8.0, optional download) |
| Map of where the photo was taken in the photo details | Done (0.9.0) |
| Maps for papers (Figures tab, Ctrl+4): studio, wizard or study layout, photos from the library or this PC | Done (0.9.1) |
| Figure export: PNG with its size in cm (300 dpi), PDF, SVG, copy to the clipboard for Word and Google Docs | Done (0.9.0) |
| Species symbols (shape and colour), legend with counts, scale bar, north arrow, locator map, numbers and a matching table | Done (0.9.0) |
| One map per year or per species, presence in 1, 2 or 10 km grid squares, rounded positions for sensitive sites | Done (0.9.0) |
| Colleagues' tables (CSV, Excel): degrees, DMS, Irish and British grid references, tetrads, ITM; Darwin Core export; study files to share | Done (0.9.0) |
| Authenticity checks with a "?" explanation each | 14 of 14 (see below) |
| Evidence inspector (error level, embedded preview, similar files, clone, noise, resampling, JPEG tables) | Done (last four 0.8.0) |
| Light and dark theme, narrow windows, keyboard on the map | Done (0.5.0) |
| Windows installer | Done |
| Android | Phase 4 |

## Authenticity checks

| ID | Check | Kind | Can say |
|---|---|---|---|
| A01 | Editing software (Software tag, XMP CreatorTool, XMP history) | metadata | fail, warn |
| A02 | Capture date vs change date | metadata | fail, warn |
| A03 | GPS time vs camera time, time zone aware | metadata | fail, warn |
| A04 | Embedded preview vs photo | pixels (JPEG) | fail, warn |
| A05 | Compression signature (tables, quality, Photoshop/Adobe segments) | structure (JPEG) | warn |
| A06 | Double compression (JPEG ghosts) | pixels (JPEG) | warn |
| A07 | Pasted-in area (shifted JPEG block grid) | pixels (JPEG) | warn |
| A08 | Recorded size vs actual size | metadata + structure | fail (crop), warn (resize) |
| A09 | Camera data present | metadata | warn |
| A10 | XMP edit history | metadata | fail, warn |
| A11 | Content Credentials (C2PA), signature verified with the c2pa library and its trust list | structure | pass, warn, fail |
| A12 | AI generation marker (IPTC Digital Source Type, C2PA) | metadata | fail |
| A13 | Copied area (clone stamp, copy-move: block matching) | pixels | warn |
| A14 | Fits its camera: size and JPEG tables compared with your other photos from the same camera | structure (JPEG) | warn |

Verdict: any failed check gives **Edit signs found**; no camera data gives **Screenshot or graphic**
(PNG, WebP, GIF, BMP or a screenshot file name) or **Metadata removed** (everything else);
one warning (soft warnings A02, A03 and an untrusted but intact A11 count only from two) gives **Inconclusive**; otherwise **No edit signs**.
The checks find evidence of editing. They cannot prove a photo is original, and GPS positions can be
faked without a trace. Measured detection and false alarm rates, and their limits: `docs/evaluation.md`.

## Command line

```
PhotoLocator.exe --self-test [samples folder] [report.txt]   quick release check (import, checks, previews, Excel)
PhotoLocator.exe --evaluate <folder> [report.md]             detection rates on a labelled folder (orig_01.jpg, edit-crop_01.jpg, ...)
PhotoLocator.exe --evaluate-library [library.db] [report.md] pixel checks on your own photos, labelled by their metadata (counts only)
PhotoLocator.exe <files or folders>                          start and add them (also: drop them onto the exe)
```

## Real-photo test checklist

The sample photos are synthetic. Please try real ones:
1. Photos straight from your phone (iPhone HEIC and/or Android JPEG) with location on.
2. The same photo after sending it through WhatsApp or Messenger.
3. A photo edited in Snapseed, Photoshop, GIMP or the phone's own editor.
4. A screenshot.
5. Check the map shows the right place and that the Excel export opens in Excel.

## Project layout

```
src/PhotoLocator.Core       metadata, checks, SQLite, import, Excel export (no UI, reused on Android)
src/PhotoLocator.Desktop    Avalonia 11 Windows app, Mapsui map
tests/                      xUnit tests (core) and headless UI tests (c2pa/ holds three c2pa-rs test images, MIT/Apache-2.0)
installer/                  Inno Setup script
samples/                    21 synthetic sample photos (made by tools/make_samples.py)
docs/evaluation.md          how well the checks work, and what the numbers do not tell you
tools/make_samples.py       regenerates the samples (pip install pillow piexif pillow-heif numpy)
tools/make_corpus.py        makes the evaluation corpus (originals and six kinds of edit)
tools/make_places.py        builds the offline place name table from GeoNames
tools/make_basemap.py       packs the Natural Earth base map for figures
```

## Third-party components

Avalonia (MIT), Mapsui (MIT), BruTile (Apache 2.0), MetadataExtractor (Apache 2.0),
Magick.NET / ImageMagick (Apache 2.0 / ImageMagick License),
Microsoft.Data.Sqlite / SQLite (MIT / public domain), ClosedXML (MIT), CommunityToolkit.Mvvm (MIT),
Material Design Icons path data (Apache 2.0), QuestPDF (Community licence: free for individuals and
companies under USD 1 million yearly revenue), NetTopologySuite (BSD), Lato font (SIL Open Font License, embedded for PDF reports),
c2pa.net / ContentAuthenticity and c2pa-rs (MIT / Apache 2.0) with the C2PA trust list, ONNX Runtime (MIT),
Avalonia.Controls.PanAndZoom (MIT). AI pack: OpenAI CLIP ViT-L/14 (MIT) and GeoCLIP (MIT, Vivanco Cepeda et al., NeurIPS 2023),
converted to ONNX. Ideas taken from Sherloq (forensic views), Immich (content search, albums, stacks) and
geotagging tools such as GeoSetter and digiKam (film strip, clock offset, track preview).
Place names: GeoNames (CC BY 4.0), bundled, made by tools/make_places.py. Plain base map for figures: Natural Earth 1:10m (public domain), bundled.
Lato Italic added (SIL Open Font License) for species names on figures.
Map data © OpenStreetMap contributors (ODbL); street tiles from tile.openstreetmap.org under the OSM tile usage policy
(light personal use, cached). Terrain: OpenTopoMap (CC BY-SA). Satellite: Sentinel-2 cloudless 2020 by EOX IT Services
(CC BY-NC-SA 4.0, contains modified Copernicus Sentinel data), for non-commercial use only.
