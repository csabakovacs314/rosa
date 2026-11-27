# ROSA 0.14.1

**ROSA: Reads Origin, Spots Alterations.** Before 0.10.0 it was called Photo Location Identifier (PhotoLocator).
The name means the compass rose (*rosa de los vientos*) on every map, and *Rosa*, the rose genus, for its main
users, botanists. Always written ROSA in capitals, so it is never read as the genus in a figure caption.

Windows app (Android later) that reads where and when photos were taken, checks them for signs of editing, keeps
everything in a local database, shows the photos on a map, makes maps for papers, checks species names and flags
introduced and invasive species for the country of each record.

Idea by Csaba Kovacs. Free for research, teaching and non-profit use.

## Run it

- `ROSA-Setup-0.14.1.exe` installs it for your user only (no admin rights), with an optional "Send to" entry.
  Coming from Photo Location Identifier 0.9.x, it replaces the old program and its shortcuts. Uninstall from Windows Settings > Apps.
- `app\Rosa.exe` is the same app as a portable exe (no install, no .NET needed).
- First start after 0.9.x: the library moves from `%LOCALAPPDATA%\PhotoLocator` to `%LOCALAPPDATA%\ROSA`. It is
  copied and checked (same number of photos, SQLite integrity check) before ROSA uses it; the old folder stays as a
  backup with a note in it. Map tiles, thumbnails and the AI pack are moved, not copied.
- First start of 0.10.0: ROSA prepares the plant name list (about 10 to 20 seconds, once, in the background; about
  170 MB next to the library).
- First start: drag the `samples` folder onto the window to try it with the 21 synthetic photos. A short tour explains the window (F1 shows it again).
- Optional AI pack (folder `ROSA-AI-pack`, called `PhotoLocator-AI-pack` before 0.10.0, about 650 MB): Settings >
  AI pack > Install. Adds search by content ("beach at sunset") and a guess of where a photo without GPS was taken. Runs offline on this PC.
- Portable mode: create an empty file `portable.txt` next to the exe. The library then lives in a
  `data` folder beside the exe instead of `%LOCALAPPDATA%\ROSA`.

## Build it yourself

Needs the .NET 10 SDK. Run `BUILD.bat`. It runs the tests and creates:
- `publish\portable\Rosa.exe` (self-contained)
- `publish\small\Rosa.exe` (needs the .NET 10 runtime)
- `publish\installer\ROSA-Setup-x.y.z.exe` (only when Inno Setup 6 is installed)

To open in Visual Studio or Rider: `Rosa.sln`. Species data: `tools/make_species.py` (sources in its header).

## From field day to paper (0.14.0)

New in 0.14.1: drag the map of a figure and it follows the pointer inside its frame; "Name the species..." on a
species that is not a species name opens a window to find it (plant list, Pl@ntNet, GBIF); the spread over time can
be saved as an MP4 video (Windows writes it) as well as a GIF.

- **Field days** (Home, or Ctrl+K; 0.15.0): ROSA asks where the photos are (Google Drive for desktop, a folder,
  OneDrive, Dropbox, iCloud, an SD card or phone drive, a zip downloaded from a cloud's website, or the library) and
  which field work (a day, dates, an area). The photos are copied unchanged into a folder of their own, so the field
  day also works offline, and grouped into stops and plants. An identification helper sits beside each plant:
  Pl@ntNet with all its photos at once, your own records nearby, the species GBIF has records of within 2 km, and the
  invasive lists of the place. Named plants become records of a study with one button (cf. kept for best guesses).
- **Published records (GBIF)** in Maps for papers: what was already known, as small grey dots behind your records,
  with the distance from each of your records to the nearest published one. "Not in GBIF" is not the same as new:
  GBIF holds what was published through it. Cite the datasets (Save > GBIF datasets used).
- **Over time**: a year slider and Play under the figure, and an animated GIF of the spread for a talk.
- **Voucher sheets**: one PDF page for each record with the photo, where, when, who, and the file's fingerprint
  and photo-check result.
- **Everything for the paper**: one zip with the figure (PNG, PDF, SVG), caption, a methods paragraph, the tables,
  voucher sheets and credits.
- **Monitoring**: present, treated, no longer found for each record; revisits of the same stand; status symbols
  and "latest visit only" on the map.

## Home (0.13.0)

ROSA opens on Home: five step cards from photos to a map (add, check, find locations, name the species, map and
export), each with what is left in numbers and one button, and a card to continue the last study. Home at the top
left and Alt+Home bring it back from anywhere. Settings, Appearance: "Open ROSA on Home" (off: the library).

## Species of a photo and plant recognition (0.12.0)

- Every photo has a **Species** field (photo details, first card). Type 3 letters to search about 1.75 million plant
  names; Enter saves. The name is checked (accepted with family, synonym with "Use the accepted name", or not found),
  and where the photo has a location ROSA shows whether the species is on an invasive list there.
- Several photos selected: "Species for all" sets one name on all of them; "Clear species" removes it.
- Library: a **Species** section (one entry per species, "Suggestion to review", "No species yet"), a Species column
  and grouping by species. Search finds species names. Maps for papers take a photo's species (or, in older libraries,
  its first tag). Excel has Species and "Species set by".
- **Identify (Pl@ntNet):** suggests the species from the picture, with Pl@ntNet's score in percent. Needs your own
  free key from my.plantnet.org (500 identifications a day). ROSA asks once before the first upload and sends only a
  smaller JPEG copy with all metadata removed (no location, date or camera data). Name the organ (leaf, flower, fruit,
  bark) or leave it to Pl@ntNet. Several photos of one plant (up to 5) can go in one request; "Identify each" sends
  one request per photo after asking. Suggestions are kept on the photo; nothing becomes the species until you press
  Use. "Try anyway" asks again with Pl@ntNet's plant check off. Settings: key, flora (load Pl@ntNet's list, sorted for
  the selected photo's place) and whether to ask before sending.
- First start of 0.12: tags that are plant names are copied once into the new Species field (tags stay as they are).

## Species names and invasive lists (0.10.0, 0.11.0)

- Plant names: GBIF Backbone Taxonomy (about 1.75 million plant names and synonyms, CC BY 4.0), offline.
  Each species of a study shows whether its name is accepted (with the family), a synonym (one click gives the
  accepted name) or not in the list (with the closest names). Typing a species suggests names.
- Introduced and invasive species: GRIIS country checklists (196 countries, version of April 2025, CC BY 4.0) and
  the EU list of invasive alien species of Union concern (114 species, up to Regulation 2025/1422) for EU countries.
  The country of a record comes from its nearest town. A species missing from a list is "not listed", never "not invasive".
- Island areas (0.11.0): GRIIS lists for the Canary Islands, Madeira, the Azores, the Galápagos Islands, Socotra,
  Ascension and Tristan da Cunha, found by where the record is.
- Island of Ireland (0.11.0): high impact and watch list species of the Invasive Species Ireland risk prioritisation (2013).
- Your own lists (0.11.0): Settings, Species lists, Add a list from a file (Excel, CSV or text; an impact column is read).
- Figures (0.11.0): "Mark invasive species (*) with a footnote" adds an asterisk in the legend and a note in the caption.
- Record fields: recorder, determiner, abundance and habitat, imported from tables and exported to Excel and Darwin Core
  (recordedBy, identifiedBy, organismQuantity, habitat, plus acceptedNameUsage, taxonID, family, countryCode,
  establishmentMeans and degreeOfEstablishment).

## What it does in 0.10.0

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
| Species names checked against the GBIF plant list, synonyms and typos, autocomplete | Done (0.10.0) |
| Introduced and invasive species for the record's country (GRIIS, EU Union list), in the study, the table and exports | Done (0.10.0) |
| Recorder, determiner, abundance and habitat for each record | Done (0.10.0) |
| Free for research and non-profit use; your own MapTiler and Pl@ntNet keys in Settings | Done (0.10.0) |
| Your own species lists, GRIIS island areas, Ireland's 2013 high impact and watch lists | Done (0.11.0) |
| Invasive species marked in the figure legend, with a footnote and caption note | Done (0.11.0) |
| Automated accessibility checks: names on every control, contrast in light and dark | Done (0.11.0) |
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
Rosa.exe         --self-test [samples folder] [report.txt]   quick release check (import, checks, previews, Excel)
Rosa.exe         --evaluate <folder> [report.md]             detection rates on a labelled folder (orig_01.jpg, edit-crop_01.jpg, ...)
Rosa.exe         --evaluate-library [library.db] [report.md] pixel checks on your own photos, labelled by their metadata (counts only)
Rosa.exe         <files or folders>                          start and add them (also: drop them onto the exe)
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
src/Rosa.Core               metadata, checks, SQLite, import, Excel export (no UI, reused on Android)
src/Rosa.Desktop            Avalonia 11 Windows app, Mapsui map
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
Plant recognition: Pl@ntNet API (my.plantnet.org), with each user's own key; pictures are sent only when the user asks.
"Powered by Pl@ntNet" logos (light and dark) from Pl@ntNet's terms of use, shown as Pl@ntNet asks.
Map data © OpenStreetMap contributors (ODbL); street tiles from tile.openstreetmap.org under the OSM tile usage policy
(light personal use, cached). Terrain: OpenTopoMap (CC BY-SA). Satellite: Sentinel-2 cloudless 2020 by EOX IT Services
(CC BY-NC-SA 4.0, contains modified Copernicus Sentinel data), for non-commercial use only.
