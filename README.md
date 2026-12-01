# ROSA 0.16.4

**ROSA: Real Observations, Spatially Arranged.** In Spanish: *Registro de Observaciones Situadas y Auténticas*.
"Real" stands for the photo checks, "Observations" for the field work, "Spatially Arranged" for the map and the
figures. (Until 0.15 the letters stood for "Reads Origin, Spots Alterations"; before 0.10.0 the program was called
Photo Location Identifier.) The name also means the compass rose (*rosa de los vientos*) on every map, and *Rosa*,
the rose genus, for its main users, botanists. Always written ROSA in capitals, so it is never read as the genus in a
figure caption.

Windows app (Android later) for botanists and anyone who records what they find with a phone camera. It does
three jobs, all on your own PC:

1. **Field work.** Brings in the photos of a field day from Google Drive, OneDrive, Dropbox, iCloud, a phone, an
   SD card or a zip, keeps a copy for offline work, groups them into stops and plants, and helps name each plant
   (Pl@ntNet, your own earlier records, GBIF records nearby, invasive lists of the place). Named plants become
   records of a study.
2. **Photos on the map, checked.** Reads where and when each photo was taken, shows them on a map, fills in
   missing locations, and checks every photo for signs of editing (14 checks).
3. **Figures for papers.** Distribution maps for Word and Google Docs (PNG, PDF, SVG), with species names checked,
   invasive species marked, published GBIF records for comparison, the spread over time, voucher sheets, Excel and
   Darwin Core.

In **English or Spanish** (0.16.0): the installer asks, Settings changes it. Figures, captions, tables and reports
have a language of their own, so a Spanish interface can still make an English paper.

Idea by Csaba Kovacs. Free for research, teaching and non-profit use.

## Run it

- `ROSA-Setup-0.16.4.exe` installs it for your user only (no admin rights), with an optional "Send to" entry. It
  first asks for the language (English or Español; the Windows language is offered first) and ROSA starts in it.
  Coming from Photo Location Identifier 0.9.x, it replaces the old program and its shortcuts. Uninstall from
  Windows Settings > Apps.
- `app\Rosa.exe` is the same app as a portable exe (no install, no .NET needed).
- ROSA opens on **Home**: a card for field days and five steps from photos to a map. Close an older ROSA before
  installing a new one.
- First start: drag the `samples` folder onto the window to try it with the 21 synthetic photos. A short tour
  explains the window (F1 shows it again).
- First start of a new version may prepare the plant name list (about 10 to 50 seconds, once, in the background;
  about 170 MB next to the library) and upgrade the library (schema 8 since 0.15.0), which is checked before use.
- The portable exe (no installer) speaks the language of Windows when it is Spanish, else English, until a language
  is chosen in Settings.
- First start after 0.9.x: the library moves from `%LOCALAPPDATA%\PhotoLocator` to `%LOCALAPPDATA%\ROSA`. It is
  copied and checked (same number of photos, SQLite integrity check) before ROSA uses it; the old folder stays as a
  backup with a note in it. Map tiles, thumbnails and the AI pack are moved, not copied.
- Optional AI pack (folder `ROSA-AI-pack`, about 650 MB): Settings > AI pack > Install. Adds search by content
  ("beach at sunset") and a guess of where a photo without GPS was taken. Runs offline on this PC.
- Portable mode: create an empty file `portable.txt` next to the exe. The library then lives in a `data` folder
  beside the exe instead of `%LOCALAPPDATA%\ROSA`.

## Languages (0.16.0)

- **Settings > Language · Idioma** (written in both languages, so it can always be found):
  - *ROSA speaks*: English or Español. The window is made in one language, so ROSA restarts to change it
    (**Restart · Reiniciar**).
  - *Figures and tables*: "Same as ROSA", English or Español, at once: figures, captions, the methods paragraph,
    Excel tables, voucher sheets, PDF reports and the paper pack. Darwin Core files stay English, as the standard
    asks.
- Which language ROSA starts in: the choice in Settings; else the one picked in the installer
  (`HKCU\Software\ROSA\Language`); else Spanish when Windows is Spanish; else English.
- Dates follow the language ("sáb 21 nov 2026"); numbers and coordinates keep the dot everywhere.
- Spanish is neutral Latin American Spanish. The words chosen, and how to correct them, are in
  [docs/translation-glossary.md](docs/translation-glossary.md). It was not yet read by a native-speaking botanist.

## Field work in five steps (0.15.0)

The full guide, for you and for colleagues on their own PCs: **[docs/field-guide.md](docs/field-guide.md)**
(Spanish: **[docs/guia-de-campo.md](docs/guia-de-campo.md)**).

1. **Once:** let the phone camera save the location (on Xiaomi, Redmi and POCO: Camera > Settings > *Save location
   info*, off on a new phone), choose how photos reach the PC, then run the **upload check**: take one photo
   outdoors, send it the way you will on field days, and in ROSA open **Field days > Check one uploaded photo...**.
   ROSA says whether the location survived and, if not, what to change. Add your free Pl@ntNet key in Settings >
   Licence and online services.

   **Ways that keep the location:** a USB cable (the safest), Google Photos downloaded in the browser (the easiest:
   **Download from Google Photos**), the Drive app's **+ > Upload**, or Syncthing over the home Wi-Fi. **Ways that
   remove it:** Share from the Gallery with its privacy option on, chat apps, e-mail with reduced size, and the
   automatic camera upload of OneDrive or Dropbox on Android. Details in the field guide, section 1b.
2. **In the field:** several photos of each plant close together (habit, leaf, flower, fruit). Photos within
   3 minutes and 20 m become one plant; a gap of 45 minutes or 500 m starts a new stop.
3. **Bring them in:** **Home > Open field days** (or Ctrl+K, "Field days"). Choose where the photos are (a place
   ROSA found by name, a folder, a few photos, a zip, the library, **Download from Google Photos**, or **Download
   from Drive** for PCs without Drive for desktop),
   which day, dates or area, a name and the recorder, then **Copy and scan**. The photos are copied unchanged into
   `Field days\<date> <place>`, with the map of the day and the GBIF species of the area, so the rest also works
   without internet.
4. **Name the plants** on the field day screen. Beside each plant: **Ask Pl@ntNet** with all its photos at once
   (and Pl@ntNet's reference pictures), **Seen here before** from your own records, **Recorded within 2 km** from
   GBIF, and an invasive badge when the name is listed for the place. Decide with **Use** (Enter or 1 to 9),
   **Uncertain (cf.)** (U), **Same as before** (S) or **Not a record** (X); **Undo** (Ctrl+Z) takes the last
   decision back, J and K move between plants. **Split here** and **Join with the plant before** fix the grouping.
   **Identify...** (or I, or a double-click on a plant) opens a large window of its own: the photo with zoom and a
   loupe, Pl@ntNet's suggestions as cards with bigger reference pictures to put next to your photo, the GBIF species
   page, and the same decisions and keys. Photos without a location have a **Why?** button that says whether the
   camera saved no location or the upload removed it, with the steps for that phone.
5. **Add N plants to the study**: one record per named plant with its location, recorder, "cf." for best guesses
   and how the name was found. From there the study goes on to a figure in Maps for papers.

Saved field days are listed first in the dialog and open as you left them; **Check for new photos** adds photos
uploaded later.

## From records to a paper (0.14.0, 0.14.1)

- **Published records (GBIF)** in Maps for papers: what was already known, as small grey dots behind your records,
  with the distance from each of your records to the nearest published one. "Not in GBIF" is not the same as new:
  GBIF holds what was published through it. Cite the datasets (Save > GBIF datasets used).
- **Name the species...** on a group that is not a plant name opens a window to find it (plant list, Pl@ntNet,
  GBIF), for one record or all of them.
- **Over time**: a year slider and Play under the figure; save the spread as an animated GIF or an MP4 video
  (Windows writes it, nothing to install).
- **Voucher sheets**: one PDF page for each record with the photo, where, when, who, and the file's fingerprint
  and photo-check result.
- **Everything for the paper**: one zip with the figure (PNG, PDF, SVG), caption, a methods paragraph, the tables,
  voucher sheets and credits.
- **Monitoring**: present, treated, no longer found for each record; revisits of the same stand; status symbols
  and "latest visit only" on the map.
- Dragging the map of a figure moves the map inside its frame; legend, scale bar and inset stay put.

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

## Everything it does

| Area | Status |
|---|---|
| Add photos / folders / drag and drop / Send to / watched folders | Done (Send to and watched folders 0.5.0) |
| Metadata: camera, time, time zone, GPS (lat, lon, altitude, accuracy, direction, GPS time) | Done |
| Formats: JPEG, HEIC, PNG, WebP, TIFF, DNG, CR2, CR3, NEF, ARW, ORF, RW2, RAF | Metadata and previews |
| SHA-256 per file, duplicate detection | Done |
| SQLite library (schema 8); back up, restore, several libraries | Done (backup and libraries 0.8.0) |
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
| Species field on every photo, plant recognition with Pl@ntNet (your own free key) | Done (0.12.0) |
| Home: field days and five steps from photos to a map | Done (0.13.0) |
| Published GBIF records on figures, spread over time (GIF, MP4), voucher sheets, everything for the paper, monitoring | Done (0.14.0, 0.14.1) |
| Field days: photos from Google Drive, OneDrive, Dropbox, iCloud, phones, SD cards, folders or zips, copied for offline work | Done (0.15.0) |
| Field day screen: stops and plants, identification helper, records with "cf." and how the name was found | Done (0.15.0) |
| Upload check: does the phone's upload keep the location? | Done (0.15.0) |
| English and Spanish, chosen in the installer and in Settings; figures and tables in their own language | Done (0.16.0) |
| Large Identify window with side-by-side comparison; Why? for photos without a location | Done (0.16.1) |
| Storage in Settings (sizes, delete each part or everything); single photos added to field days | Done (0.16.3) |
| Cleaning up made plain: Delete field day (copies to the Recycle Bin), Remove from ROSA, Start over | Done (0.16.4) |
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
src/Rosa.Core               metadata, checks, SQLite, import, species, figures, field days (no UI, reused on Android)
src/Rosa.Desktop            Avalonia 11 Windows app, Mapsui map
tests/                      xUnit tests (core) and headless UI tests (c2pa/ holds three c2pa-rs test images, MIT/Apache-2.0)
installer/                  Inno Setup script
samples/                    21 synthetic sample photos (made by tools/make_samples.py)
docs/field-guide.md         field work step by step, for users and colleagues
docs/guia-de-campo.md       the same in Spanish
docs/translation-glossary.md  the Spanish words chosen, and how translation works
docs/evaluation.md          how well the checks work, and what the numbers do not tell you
tools/make_samples.py       regenerates the samples (pip install pillow piexif pillow-heif numpy)
tools/make_corpus.py        makes the evaluation corpus (originals and six kinds of edit)
tools/make_places.py        builds the offline place name table from GeoNames
tools/make_basemap.py       packs the Natural Earth base map for figures
tools/make_species.py       builds the plant name list and the invasive lists (sources in its header)
tools/i18n.py               marks texts of the views for translation, lists texts without Spanish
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
Published records and species recorded nearby: GBIF occurrence API (gbif.org); only a species and an area are sent.
Cite the datasets used (Save > GBIF datasets used). MP4 videos are written by Windows' own media encoder.
"Powered by Pl@ntNet" logos (light and dark) from Pl@ntNet's terms of use, shown as Pl@ntNet asks.
Map data © OpenStreetMap contributors (ODbL); street tiles from tile.openstreetmap.org under the OSM tile usage policy
(light personal use, cached). Terrain: OpenTopoMap (CC BY-SA). Satellite: Sentinel-2 cloudless 2020 by EOX IT Services
(CC BY-NC-SA 4.0, contains modified Copernicus Sentinel data), for non-commercial use only.
