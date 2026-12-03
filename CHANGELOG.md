# Changelog

## 0.16.6 (3 Dec 2026): removing photos from a field day, names on its map, symbols apart

- **Remove photo...** and **Remove plant...** on the field day screen (also Delete on a photo or in the list of
  plants, and the right-click menus). ROSA asks first. A photo ROSA copied for the field day leaves ROSA and its file
  goes to the Recycle Bin; a photo that was in the library before stays there. **Check for new photos** no longer
  brings removed photos back (library schema 9 remembers them); choosing one again with **Add photos...** does.
- The field day map writes each plant's name beside its mark (species in italics, "Plant 2" until named), slightly
  larger.
- A plant can be added to more than one study. Before, a plant added to any study could never be added again, so
  opening a field day from **Maps for papers > Add photos > From a field day** for a new figure left only Close to
  press. The study box now starts with the figure's study, and a line says why the add button is grey when it is.
- **Maps for papers: Move overlapping symbols apart** (on by default, also for saved figures): records at one spot,
  or closer than a symbol, are set in a small ring (a spiral when there are many), each with a thin line to its true
  position, so every record can be seen and counted. Numbers follow their symbols. The caption says so when it
  happens. The field day map uses it too.
- English and Spanish. Field guides and tests updated.

## 0.16.5 (1 Dec 2026): getting photos to the PC with their location

The help said Google Photos was not supported. It is: a download in the browser keeps the location (only its
interface for apps removes it). The ways are now ranked in the app and in the field guide:

- **Field days** has a card **Getting the photos to this PC, with their location**: a USB cable (the safest),
  Google Photos (the easiest), Google Drive's + and Upload, and what removes the location (Share from the Gallery with
  its privacy option on, chat apps, e-mail with reduced size, the automatic camera upload of OneDrive or Dropbox on
  Android).
- **Download from Google Photos** opens photos.google.com; select the day's photos, press Shift+D, and ROSA takes the
  zip from Downloads by itself, as with Drive. **More in the field guide** opens the guide at that section.
- The upload check's advice now names the USB cable and Google Photos too.
- Field guide (English and Spanish), section 1: the camera setting by maker (Xiaomi, Redmi and POCO have it off on a new
  phone), a table of the ways with how sure each is (USB about 99 %, Syncthing about 95 %, Google Photos about 90 %,
  Drive about 70 %), every answer of the upload check, and new rows in "When something goes wrong". README updated.
- English and Spanish. Test: the card, Download from Google Photos waiting for the zip, the field guide link.

## 0.16.4 (1 Dec 2026): cleaning up made plain

Cleaning up test photos led to "New empty library...", which opened a Windows Save box in Documents. Removing
things now sits where people look, says what goes, and can be undone:

- **Delete field day...** (on the field day screen, and **Delete...** in the Field days list, instead of Forget):
  one question with counts. The field day and the photos ROSA copied for it leave ROSA, and the copies go to the
  **Recycle Bin**. Photos that were in the library before stay; records in studies stay; the photos on the phone or
  in Google Drive are never touched.
- **Remove from ROSA** (was "Remove from library"): in the toolbar whenever photos are selected in the library, in
  the right-click menu of the list and the grid, and with the **Delete** key. Ctrl+Z puts them back; files on disk
  are not changed.
- **Settings > Library**: says what the library holds ("21 photos, 2 field days, 1 study"), and has **Start over with
  an empty library...**: a backup zip is saved first to Documents\ROSA backups (Restore a backup brings it all
  back), then the library, the field day copies and the thumbnails are deleted and ROSA starts again, empty.
- Library files (Open another library, New empty library, Default library, recent libraries) moved under **More
  library options**, closed by default. New empty library over an existing file now really starts empty, and
  refuses the library in use.
- **Settings > Storage** lists libraries made by Restore a backup..., so they can be deleted.
- English and Spanish. Tests: deleting a field day (copies to the Recycle Bin, original untouched), Remove from ROSA
  in the toolbar, menu and Delete key with undo, Start over with its backup, restored backups in Storage.

## 0.16.3 (1 Dec 2026): Storage in Settings, and single photos for field days

- **Settings > Storage on this PC** lists what ROSA keeps in its own folders, each part with its size and a
  **Delete...** button that says first what happens: map tiles, thumbnails and previews, the plant list, the AI pack,
  field day copies, the library and the old PhotoLocator folder. Caches and leftovers go at once. Parts in use
  (library, plant list, AI pack, field day copies) are deleted after ROSA closes, by a second ROSA that waits for it,
  and ROSA starts again. **Delete everything ROSA stored...** removes the library, copies, settings, plant list, AI
  pack and caches, and leaves ROSA closed, so the next start is like the first. Photo files outside ROSA's folders are
  never touched; a library you opened from your own file stays.
- Deleting field day copies also removes those photos and the field days from the library; records already added to
  studies stay. Only ROSA's own field day folders are deleted, never other files in a folder you chose.
- **Plant lists of earlier versions are cleaned at start** (each version unpacks its own, about 160 MB).
- The old PhotoLocator library is never moved again once it was moved, so a library deleted in Settings does not
  come back from it.
- **Add photos...** on the field day screen: one photo or a few, chosen by hand (for example one copied from the phone
  later). They are copied unchanged into the field day's folder, added to the library, and join the plant they were
  taken at (3 minutes, 20 m), or become new plants. Photos dropped on the field day screen join it too.
- **One or more photos...** in the Field days dialog starts a field day from single files.
- In English and Spanish. Tests: Storage (sizes, a cache deleted at once, the old folder, the library after closing,
  everything), old plant lists, the moved library; a photo added to a field day joins its plant, a far one makes a new
  plant, the same photo again, a file that is not a photo, a field day started from two photo files.

## 0.16.2 (1 Dec 2026): ROSA recognises a phone's privacy option for sharing

- A photo shared from the phone with its privacy option on still has the camera app's data, but the location, the
  phone model and the capture time are taken out and an empty GPS section is left. The upload check and **Why?** now
  say so ("Sharing removed the location and the phone's details") and give the steps: turn off **Remove location
  info** in the Xiaomi, Redmi and POCO Gallery's share screen (the option in Samsung's Gallery, Options and Location
  on iPhone), or skip sharing: a USB cable (File transfer, DCIM, Camera) or the Drive app's + and Upload.
  Before, such a photo was called "sent through a chat app". Found on a POCO X8 Pro Max photo shared to the PC.
- In English and Spanish. Test: a photo with that exact pattern, and a chat app photo still gets the old answer.

## 0.16.1 (1 Dec 2026): a large Identify window, and why photos have no location

- **The Identify window.** On the field day screen, **I**, a double-click on a plant or **Identify...** opens a
  window of its own at about 90 % of the screen (its size and place are remembered, so it can live on a second
  monitor). Your photo large with zoom and a loupe; the plant's photos with their organs; Pl@ntNet's suggestions as
  cards with family, common names, the score in percent, the invasive badge for the place, *seen here before* in
  your records, *recorded nearby* in GBIF and a button for the GBIF species page; up to six bigger reference
  pictures per suggestion, and **a click puts one next to your photo** to compare. The decision bar and keys are the
  same as on the screen (Enter, 1 to 9, U, S, X, Ctrl+Z, plus +, -, 0, L and Esc); J and K move through the plants
  and the screen behind follows. The side panel stays for quick decisions.
- **Why? for photos without a location.** The yellow line has a **Why?** button: ROSA reads the first photo again
  and tells whether *the camera did not save a location* (no GPS section in the file at all) or *the upload removed
  it* (an empty one), with the steps for the phone that took it: Xiaomi, Redmi and POCO (Save location info, off on
  a new phone), Samsung, Pixel, Huawei, OnePlus, Motorola, iPhone, and the Android camera permission. The upload
  check on the Field days dialog gives the same answer.
- **Fixed:** a field day where no photo has a location said the species nearby "could not be fetched (no
  internet)". It now says they need a location, and that no photo of the day has one yet.
- The camera name is no longer doubled ("Canon EOS R6", not "Canon Canon EOS R6").
- Everything new is in Spanish too, and the guides (field-guide.md, guia-de-campo.md) describe both.
- Tests: core (the GPS section, the advice for each phone maker, Spanish), UI (the window opens with I and the
  button, compares a reference picture, decides with 1, moves with J and K, undoes, closes with Esc and remembers
  its size, closes with the field day; Why? on a camera photo without GPS; the Spanish walk now includes the window).

## 0.16.0 (30 Nov 2026): ROSA in Spanish, a new name for the letters, an Undo button

- **A new meaning for ROSA: Real Observations, Spatially Arranged.** In Spanish: *Registro de Observaciones
  Situadas y Auténticas*. The program now does field work, puts photos on the map and makes figures, so the letters
  say that: real (the photo checks), observations (the field work), spatially arranged (maps and figures). In About,
  the README and the installer.
- **Spanish interface.** Every screen, message, tooltip and screen-reader name in neutral Latin American Spanish
  (about 2,400 texts): Home, field days, the identification helper, the library, details and checks, the inspector,
  the viewer, Maps for papers, table import, Settings, the tour, file dialogs and the installer. Dates in Spanish
  ("sáb 21 nov 2026"); numbers and coordinates keep the dot.
- **The language is chosen in the installer** (English or Español, the Windows language offered first) and kept in
  `HKCU\Software\ROSA\Language`. **Settings > Language · Idioma**, written in both languages, changes it later;
  ROSA restarts for it (**Restart · Reiniciar**). The portable exe follows the language of Windows until one is
  chosen.
- **Figures and tables have a language of their own** (Settings, "Figures and tables": same as ROSA, English or
  Español), applied at once: the figure (legend, scale, notes), the caption, the methods paragraph, Excel tables,
  voucher sheets, PDF reports and the paper pack. A Spanish interface can make an English paper, and the other way
  round. Darwin Core stays English, as the standard asks.
- **Undo button** on the field day screen, next to Not a record: it says which plant it puts back. Ctrl+Z and the
  message bar's Undo still work.
- **The tour** (F1) starts with Home and field days.
- The details tabs (Summary, Checks, File) are a little smaller, so they fit in one row in both languages.
- **Docs**: docs/field-guide.md (new in 0.15.0, now with the Undo button and languages), its Spanish version
  docs/guia-de-campo.md, and docs/translation-glossary.md (the words chosen, for a native speaker to check).
  Both guides are installed next to ROSA in a docs folder.
- How it works: English is the key. Views use `{l:T '...'}`, texts from view models go through a converter, and
  texts built at run time are matched against keys with numbered places (Rosa.Core.Text.L). tools/i18n.py marks new
  texts and lists the ones without Spanish.
- Tests: core 265 (the Spanish table and its places, texts with numbers, sentences, lines, Excel in the export
  language); UI: ROSA in Spanish from the installer on every screen (a test fails when a text that reads as English
  is left; screenshots of each screen), Settings change the interface after a restart and the exports at once,
  where the language comes from. All English tests unchanged. Self-test: the Spanish table and a Spanish Excel table.

## 0.15.0 (27 Nov 2026): field days, from Google Drive or any folder, with an identification helper

- **Where are the photos?** Field days (Home, the command palette, Add photos in Maps for papers) open with a dialog
  instead of the 0.14 inbox. It offers the places it finds on this PC by name: Google Drive for desktop (its drive
  letter or mirrored folder), OneDrive, Dropbox and iCloud folders, and cameras, SD cards and phones that show up with
  a DCIM folder; folders used before come first. Or: any folder, a zip file, or the photos already in the library.
  ROSA only reads there; it never changes or deletes anything.
- **Download from Drive** for PCs without Drive for desktop (colleagues on their own PCs): opens drive.google.com,
  and when the folder is downloaded ROSA takes the zip from the Downloads folder by itself, all parts of a split
  download, once the browser has finished. No Google sign-in, no Google Cloud project. Zips from OneDrive, Dropbox or
  iCloud's websites work the same way ("Zip file...").
- **Which field work?** The days that have photos, with how many ("Wed 14 Oct · 3"), the newest chosen already; or
  dates from and to; or all dates; and "Only in an area" (a known place: favourite places, studies, earlier field
  days; typed coordinates and a distance; or the middle of the photos found). Photos without a location stay when
  taken within half an hour of one in the area. A preview says what will happen before anything is copied: "3 photos:
  all with location. 111 KB will be copied to this PC", screenshots left out, photos already in ROSA.
- **No needless downloads**: dates in file and folder names (PXL_20261121_..., IMG_20261121_..., a "2026-11-21"
  folder) decide first, so photos of other days in a Drive or OneDrive folder that is online only are never opened.
- **Copied for offline work**: the photos of the field day are copied unchanged (same bytes, same names) into
  Field days\2026-10-14 Dublin\ next to the library (Settings, Field days: another folder), added to the library, and
  the street map of the day and of each plant plus the species GBIF has records of nearby are kept on this PC.
- **The field day screen**: the plants in time order, grouped into stops (45 minutes or 500 m) and plants (3 minutes
  and 20 m: leaf, flower and habit pictures of one plant); split and join with buttons. The map of the day (no name
  yet: grey dot, named: green square, this plant: orange triangle) switches to 300 m around the plant. The photos of
  the plant, each with the organ it shows.
- **Identification helper**: Pl@ntNet with all photos of the plant in one request (up to 5, with their organs) and
  its reference pictures beside yours; "Seen here before" from your own named photos and records (this stand within
  50 m, else within 1 km); "Recorded within 2 km" from GBIF (one request, only the place is sent); the invasive lists
  of the place on the name and on each suggestion (icon and text, not colour alone). Each source keeps its own score.
- **Decisions**: Use, Uncertain (cf.), Same as before, Not a record; Ctrl+Z undoes. Keys: Enter, 1 to 9 for a suggestion,
  J/K next and previous plant, U, S, X, Ctrl+Z. The name goes onto the plant's photos too.
- **Add N plants to the study**: one record per named plant with a location (its first located photo), with the
  recorder, "cf." for best guesses and how the name was found. Records now have a qualifier and identification
  remarks: in the library (schema 8), in .rosastudy files, in Excel ("Qualifier", "How the name was found") and in
  Darwin Core (identificationQualifier, identificationRemarks).
- **Upload check**: "Check one uploaded photo..." and "Check the newest photo" read a real photo and say whether its
  location survived the way it was uploaded, with what to try on Android and on iPhone when it did not.
- **Saved field days**: listed first in the dialog, open as they were left, "Check for new photos" adds photos
  uploaded later to the same folder, "Forget..." takes one off the list (photos, copies and records stay).
  Settings: open the last field day straight away.
- Tests: core 259 (dates in names, filters, plant grouping, folder and zip sources, copies unchanged and once, cancel
  leaves nothing, the zip pickup with parts and a running download, places found, the upload check, seen here,
  GBIF facets, Pl@ntNet reference pictures, schema 8 and the upgrade, cf. through study files and Darwin Core);
  UI: field day from Google Drive end to end, Download from Drive and the upload check, the library as a source;
  the dialog and the screen are part of the accessibility audit (614 controls). Self-test: Drive folder found, a
  field day copied unchanged, a zip picked up, the upload check, a date from a phone's file name.

## 0.14.1 (26 Nov 2026): the map follows the pointer, "Name the species", MP4 video

- **Moving the map.** Until now the whole picture (map, legend, scale bar, inset) slid over the page while the mouse
  was down, white page showed behind it, and the map was drawn once at the end; the picture could be left hanging
  off the page. Now the map itself is drawn again under the pointer while you drag, inside its frame; the page, the
  legend, the scale bar and the inset stay where they are. The preview draws one picture at a time and always ends
  with the newest state, so fast mouse moves cannot pile up. A lost mouse (another window took it) puts the map back.
- **Name the species.** In Maps for papers a species that is not a species name ("No species", "Unnamed", a tag, a
  typo: "Not in the plant list") has a button "Name the species...". It opens a window with the records of that
  group: on the left the records with their photos, on the right the photo, the name box (the plant list answers
  after three letters and checks the name while you type) and "Ask Pl@ntNet" for the photo, with its suggestions and
  scores. "Use for this record" names one and moves to the next; "Use for all N" names the rest when they are the
  same species. A name the plant list does not have (an animal, a fungus, a very new name) can be used as written,
  or looked up at GBIF first (only the name is sent). The photo of a record gets the name too when it had none, so
  the library and the voucher sheets agree. Nothing is set until Use; Esc or Close leaves the rest as it was.
  Without a Pl@ntNet key the window says how to get one.
- **MP4 video.** Over time bar: "Save as video (MP4)..." beside "Save as GIF...". The video (H.264, 30 frames a
  second, a second for each year, three for the last) is written by the video encoder that is part of Windows 10
  and 11, so nothing had to be bundled. Windows N editions need Microsoft's Media Feature Pack; the GIF works
  everywhere.
- Tests: the drag with background drawing (60 moves, page never moves, ends where the mouse was let go), the naming
  window (one by one, all, Pl@ntNet with a fake service, GBIF look-up with a fake service, Esc), the window in the
  accessibility audit. Self-test on Windows writes an MP4 and checks it.

## 0.14.0 (26 Nov 2026): published records, field day inbox, spread over time, voucher sheets, the pack, monitoring

- **Published records (GBIF).** Maps for papers, card "Published records (GBIF)": "Get published records" asks
  GBIF.org (free, no account) for the published records of each species of the study in the area of your records
  and of the map. Sent: the species and a latitude and longitude box. Not sent: your records or photos. They are
  kept in the library (schema 7) and drawn as small grey dots behind your own symbols when "Published records
  (GBIF)" is ticked under On the map; the legend counts them and the caption says where they are from and when.
  Each record gets the distance to the nearest published record of its species ("0.6 km", or "none within 10 km";
  column in the Study table and in Excel), and the card sums it up ("1 of 6 records have no published record of
  their species within 10 km"). The distance is 10 km unless changed under Records > Monitoring and published
  records. At most 3,000 records are fetched for one species; beyond that "none within" is never claimed.
  Names the offline plant list does not have (animals, fungi) are looked up at GBIF; a match to a genus only is
  refused. Save > "GBIF datasets used" writes the datasetKey and count list GBIF asks for when a derived dataset
  (one DOI to cite) is registered.
- **Field day inbox.** Home shows "N photos are not a record yet, from M visits" with Open the inbox (also in the
  command palette and under Add photos in Maps for papers). Photos with a capture time that are not in a study yet
  are sorted into visits: a pause of 45 minutes or a move of 500 m starts a new one. Each visit shows when, the
  nearest place, small pictures, and a species box (filled in when its photos are named already). "Add N records"
  puts the photos with a location into the chosen study and writes the species onto the photos that had none;
  "Not records" sets a visit aside (Undo), "Set all aside" clears old photos; "Show in the library" selects the
  photos there, for a closer look or Identify. Photos without a location stay until they have one.
- **Spread over time.** When the records span more than one year, an "Over time" bar under the figure: a slider
  ("Up to 2022", right end: all years), Play (about a year a second) and "Save animation": an animated GIF with one
  frame for each year, the year on the map and one steady legend, for PowerPoint, Google Slides or the web. The map
  area now stays put while the years change (it fits the records of all years).
- **Voucher sheets.** Save > "Voucher sheets (PDF)": one A4 page for each record of the figure with the photo, a
  small map, the name as recorded and the accepted name, lists, date, status, abundance, habitat, recorder,
  determiner, coordinates, grid reference, uncertainty, the nearest published record and, for photo records, the
  file name, its SHA-256, camera, capture time and the result of the photo checks. A Pl@ntNet identification is
  named as such.
- **Everything for the paper.** Save > "Everything for the paper (zip)": the figure as PNG, PDF and SVG, caption.txt,
  methods.txt, records.xlsx, records-darwin-core.csv, the voucher sheets, the animation (when there are years),
  gbif-datasets.csv (when grey dots are on), credits.txt and a README that says what each file is. "Copy a
  paragraph for the methods section" writes the methods text alone: only what the figure really used.
- **Monitoring.** Every record has a status: present, treated or no longer found (column "Found" in the Study
  table, Status menu for several rows, "I went back today" adds a visit at the same place). Records of one species
  within 50 m (changeable) are visits to the same stand: column "Stand" ("Stand 3, visit 2 of 3") and a Monitoring
  card ("12 stands: 7 present, 3 treated, 2 no longer found"). Figure settings, Records > Monitoring and published
  records: "Status symbols" (filled, white centre, hollow: readable without colour, with a legend key and a caption
  sentence) and "One symbol for each stand: its latest visit". Table import reads a Status column ("treated",
  "sprayed", "eradicated", "not found"). Excel gets Status, Stand and Visit; Darwin Core gets occurrenceStatus
  (absent for "no longer found").
- Fixed: a shared study file (.rosastudy) lost recorder, determiner, abundance and habitat; they travel now, with
  the status.
- Study table: columns keep a readable width and the table scrolls sideways instead of squeezing them away.
- Library schema 7 (status of a record, published records, inbox). Older libraries are upgraded at first start.
- Tests: core 233 (GBIF request shape, paging, cap, errors, name match, distances, stands, status words, table
  status, visits, methods paragraph, schema 7 and the upgrade from 0.13), UI 95 (published records with a fake
  GBIF, monitoring, slider and animation, voucher sheets and the pack, the inbox; the inbox is part of the
  accessibility audit). Self-test: stands, dots and year label, animated GIF, voucher sheets, methods, visits.
- GBIF's live answers were read on 26 Nov 2026 to check the field names the client relies on (occurrence search:
  offset, limit, endOfRecords, count, results with key, datasetKey, decimalLatitude, decimalLongitude, year;
  species match: usageKey, acceptedUsageKey, matchType, species). 622 records of Japanese knotweed around Cork.
- Not done: MP4 video (the animation is a GIF; a video would need a bundled encoder). The app's own request to
  GBIF has not been run on the PC (the tests use a fake GBIF): try "Get published records" with internet.

## 0.13.0 (24 Nov 2026): Home, the start page

- Home (layout B of the five start-page plans): the work as five step cards, from photos to a map. Each card says what
  is left in numbers and has one button: 1 Add photos (in the library), 2 Check them (need attention: Review N),
  3 Find locations (without a location, screenshots left out), 4 Name the species (Pl@ntNet suggestions to review,
  or photos named and species), 5 Map and export (studies with records: Make a map). A finished step gets a check
  mark instead of its number; the first step with work left gets the one accent button.
- "Continue: <study>" card for the study last opened in Maps for papers (records, figures, species), with
  Open the study and Open the library.
- ROSA opens on Home. Home at the top left of the command bar, and Alt+Home, bring it back from anywhere: Maps for
  papers (saved first), the inspector, the viewer and Settings close. Home is in the command palette too.
- Leaving Home: any step, Open the library, a search (it then looks in all photos), the list, grid or map view
  commands, Find locations. "Back to photos" in Maps for papers goes to the photos, as before.
- Settings, Appearance: "Open ROSA on Home"; off opens the library as before 0.13.
- An empty library opens on Home with step 1 as the accent; leaving it shows the first-run card.
- Five cards in a row on a wide window, three, two or one on narrower ones; the filters button of a narrow window is
  hidden on Home (there are no filters there).
- Tests: Home at start with the counts and one accent step, every step's destination, Alt+Home and Home from Figures,
  the inspector and Settings, search from Home, done steps, Continue, the empty library, narrow windows, the
  setting; Home is part of the accessibility audit. Library tests start in the library as before.

## 0.12.2 (24 Nov 2026): dragging the map of a figure

- Fixed: dragging the map in Maps for papers moved it only part of the way (about 40 %, more or less depending on
  how many mouse moves Windows sent). The distance was measured against the picture, which itself moves with the
  pointer during the drag; it is now measured against the preview area, so the map ends where you let go.
- Fixed: when the mouse button came up outside the preview (another window took the mouse), the map kept following
  the pointer. The drag is now cancelled.
- Fixed: the Studio and Study previews share one figure, and the hidden one could set the size of the picture, so the
  page could be bigger than the preview and cut off at the top and bottom. Only the preview on screen sets the size,
  and it sets it again when it comes back on screen.
- Tests: the map dragged with 30 small mouse moves in Studio and Study ends exactly under the pointer; a lost mouse
  button does not leave the map moving; the page fits the preview in Studio, Study and a smaller window.

## 0.12.1 (24 Nov 2026): the official "Powered by Pl@ntNet" logo

- The official logo from Pl@ntNet's terms of use (light version on the light theme, dark version on the dark theme)
  in the Species card of the photo details and in Settings, Plant recognition; it opens my.plantnet.org.
- About uses Pl@ntNet's suggested acknowledgement: the image-based plant species identification service used is
  based on the Pl@ntNet recognition API, regularly updated and accessible through https://my.plantnet.org/.

## 0.12.0 (24 Nov 2026): a species on every photo, and plant recognition with Pl@ntNet

- Species field on each photo (library schema 6): in the photo details, first card. Searches the GBIF plant list as you
  type (3 letters), checks the name (accepted with family, synonym with "Use the accepted name", not found with the
  closest name) and, for photos with a location, shows the invasive lists that have the species there.
- Several photos: "Species for all", "Clear species", and a line saying which species the selection has.
- Library: Species section (each species with its count, "Suggestion to review", "No species yet"), Species column,
  Group by Species, search finds species. Excel export: Species and "Species set by" after the file name.
- Maps for papers take the photo's species; the first tag is only used when no species is set. Texts in Figures,
  the library picker and the wizard say so.
- Plant recognition with Pl@ntNet (your own free key, 500 identifications a day):
  - Identify in the photo details, with "The picture shows" (let Pl@ntNet decide, leaf, flower, fruit, bark).
  - Up to 5 suggestions with Pl@ntNet's score in percent, family and common names; Use sets the species
    ("Pl@ntNet suggestion (87 %), accepted by you"). Suggestions are only suggestions until you press Use.
  - Several photos of the same plant: "Identify as one plant" (up to 5, one request); "Identify each" asks first,
    then sends one request per photo and keeps the suggestions for review.
  - "Pl@ntNet found no plant": Try anyway asks again with the plant check off (Pl@ntNet's advice for research use).
  - Asks before the first upload. Only a smaller JPEG copy goes out (shorter side at most 1280 px, quality 90) with all
    metadata removed: no GPS position, date, camera or serial number. The original is not changed.
  - Plain messages for a missing or wrong key, the daily limit (back at midnight UTC), no connection and server errors.
    The key never appears in messages. Identifications left today are shown.
  - Settings: key with "Get a free key", flora list from Pl@ntNet (sorted for the selected photo's place), "Ask before
    sending pictures to Pl@ntNet". About and the details card credit Pl@ntNet.
- First start of 0.12: tags that are plant names are copied once into the Species field; tags are not changed.
- Tests: core tests for the Pl@ntNet client (answer, request, errors, floras) and schema 6; UI tests for the species
  box, several photos, identification with a fake Pl@ntNet (asking once, together, each, no plant, daily limit, key
  rejected, declined question), floras, tags to species, and the copy without metadata. Self-test: species saved, copy
  without GPS, HEIC copy; with ROSA_PLANTNET_KEY set, one real request.

## 0.11.0 (24 Nov 2026): your own species lists, island lists, Ireland's lists, invasive marks in the legend

- Your own species lists: Settings, Species lists, Add a list from a file. Excel, CSV or a text file with one name per
  line; an impact or category column is read too ("high", "medium", "low", "watch list", "introduced"). Choose where
  it applies (everywhere, a country, an island area or the island of Ireland) and the category for names without one.
  ROSA shows what it read before adding. Lists are kept in species-lists.json next to the library and survive updates;
  Remove takes a list out again (the file you added it from is not touched). Synonyms find a list through the accepted name.
- Island of Ireland: the high impact species (47) and the watch list (49 high-risk species not yet recorded) of the
  Invasive Species Ireland risk analysis and prioritisation (2013), for Ireland and Northern Ireland. Watch-list species
  get a red "Watch list" badge. Medium impact species are not named in that report: add them as your own list.
- GRIIS island and area lists: the Canary Islands, Madeira, the Azores, the Galápagos Islands, Socotra, Ascension and
  Tristan da Cunha are found by where a record is. GRIIS lists with wrong place codes now go to the right country
  (Seychelles, Cayman Islands, Cabo Verde, Anguilla, Caribbean Netherlands, Micronesia, Antarctica). Left out: about
  880 lines with unusable place codes, down from about 9,200.
- Figures: "Mark invasive species (*) with a footnote" in Look, under Legend. An asterisk after each species a list has
  as invasive where its records are, and a short footnote ("* Invasive in Ireland (EU list, Ireland 2013 and 2 more)");
  the caption says the same.
- Animals, fungi and algae on the invasive lists (zander, Asian hornet, crayfish plague) show as "Not a plant: on the
  invasive species lists" instead of a possible typo.
- Badges wrap in the narrow species panel instead of being cut off.
- Accessibility: new automated checks on every screen (library, grid, map, details, Settings, Figures studio and study):
  all 368 controls have a name a screen reader says (WCAG 4.1.2), and text and badge colours have at least 4.5:1
  contrast and borders 3:1 in light and dark (WCAG 1.4.3, 1.4.11). A pass with Narrator itself is still to do by hand.
- Tests: new core tests (island areas, Irish lists, watch list, list files and categories, own lists) and UI tests
  (adding a list in Settings, legend marks, accessibility audit, contrast); self-test checks the Canary and Irish lists
  and an own list.

## 0.10.0 (24 Nov 2026): ROSA, species names and invasive species

Photo Location Identifier is now **ROSA** (Reads Origin, Spots Alterations), with a new icon: a five-petal wild rose
whose coral top petal points north like a compass needle. Free for research, teaching and non-profit use.

- New name everywhere: window, Rosa.exe, installer (ROSA-Setup-0.10.0.exe), captions ("Map made with ROSA"), study
  files (.rosastudy; .plstudy files from 0.9.x still open).
- Upgrade from 0.9.x: the installer replaces the old program, its folder and shortcuts (one entry in Windows Settings).
  At its first start ROSA copies the library and settings from %LOCALAPPDATA%\PhotoLocator to %LOCALAPPDATA%\ROSA,
  checks the copy (same number of photos, SQLite integrity check) and only then moves map tiles, thumbnails and the
  AI pack. The old folder stays as a backup with "MOVED TO ROSA.txt" in it. If the old app is still open, or the
  copy fails, ROSA uses the old folder for that run and says so.
- Species names: every species of a study is checked against the GBIF plant list (1.75 million names and synonyms,
  offline): accepted (with family), synonym (button: use the accepted name) or not in the list (button: use the
  suggested name). Typing a species name suggests names from the study and from the list.
- Invasive species: a badge on each species (icon and text, red for invasive, yellow for introduced) and a "Listed as"
  column in the records table, for the country of each record: GRIIS country checklists (196 countries, April 2025)
  and, in EU countries, the EU list of invasive alien species of Union concern (114 species). Synonyms find the lists
  of the accepted name ("Fallopia japonica" finds the EU entry for Reynoutria japonica). Missing from a list means
  "not listed", never "not invasive".
- Record fields: recorder, determiner, abundance and habitat; guessed from table headers on import, editable in the
  records table, in the Excel table and in Darwin Core (recordedBy, identifiedBy, organismQuantity, habitat), which also
  gets acceptedNameUsage, taxonID (GBIF), family, countryCode, establishmentMeans and degreeOfEstablishment.
- Settings, Licence and online services: confirm research or non-profit use (asked once in the message bar, on
  trust, nothing sent); your own MapTiler key for the street map; your own Pl@ntNet key, kept for plant recognition
  in a later version. About lists the data sources and their licences.
- Fixed: file pickers with several types ("csv;xlsx") showed no matching files.
- Tests: Rosa.Core.Tests and Rosa.Desktop.UiTests (renamed), with new tests for the library move, species names and
  lists, record fields, exports and settings; self-test checks the species data. The headless map wait now forces a
  layout pass when the map stays without a size (the 0x0 failure seen on the PC).
- Not yet: the national impact lists of Ireland (NBDC) and other countries, island lists of GRIIS, marking invasive
  species in the figure legend, the Narrator and high-contrast pass on the real build.

## 0.9.1 (23 Nov 2026): maps for papers always on, photos from the library or this PC

- The Figures tab (Ctrl+4) is always there; nothing to switch on. Photo checking is unchanged: Figures only opens when
  you choose it. A setting "Off" kept from 0.9.0 now means Studio.
- Layout is easy to change: Layout Studio / Wizard / Study at the top of Figures (also inside the wizard, where what
  you chose comes along as a study), Ctrl+Shift+1 / 2 / 3, the command palette (Ctrl+K) and Settings.
- One Add photos button in Studio and Study, with: Choose from the library (search, tag, Only with a location, tick,
  species name), the photos selected in the library, Photo files from this PC, A folder of photos from this PC.
  Files from the PC go into the library too (checked like any other) and onto the figure; a copy of a library photo
  under another name is found by its content, so it is not added twice. Ctrl+O in Figures does the same.
- Wizard step 1: "Photos you choose" with Choose from the library and Photo files from this PC.
- Messages say how many photos had no location (place them by hand in the library first) or were on the figure already.
- Fixed: an inspector map (noise, clone, resampling, ELA) asked for before any thumbnail of that photo could fail with
  "unable to open" (its cache folder was not made), and a map pushed out of memory was never loaded again. Inspector
  maps no longer wait behind thumbnails either.

## 0.9.0 (23 Nov 2026): maps for papers

The photo details now show a real map of where the photo was taken, below the picture, with zoom and a Larger map
button (street map, or the offline map without internet).

Maps for papers: figures of where species were found or photographed, ready for Word and Google Docs. Off by default,
so the app stays a simple photo checker; switch it on in Settings > Maps for papers and pick a layout. The layout can be
changed at any time; the figures stay the same.
- Studio: one figure, the species list on the left, the figure in the middle, every option on the right.
- Wizard: three steps (what to show, how it looks, save), for a map now and then. Can keep the result as a study.
- Study: a project per paper with several figures, the records table, and one file to share with colleagues.

Figures
- Each species (the photo's tag, or the column of a table) gets its own shape and colour, so a grey print still works.
  Scientific names are written in italics.
- Legend with counts, scale bar, north arrow, locator map, latitude and longitude lines, town names, numbers that match
  the table. Drag the legend, scale bar, north arrow or locator map to another corner.
- Base maps: plain (Natural Earth coast, rivers, lakes and borders, offline, crisp at any size), pale street map,
  street map, terrain, satellite.
- One small map per year (cumulative: how a species spread) or per species; presence in 1, 2 or 10 km grid squares
  (Irish Grid or British National Grid); positions rounded to 1 or 10 km for sensitive sites.
- Sizes in cm (page width, half width, full page, slide or your own) at 150, 300 or 600 dpi. The PNG carries its dpi,
  so Word and Google Docs insert it at the right size. Also PDF and SVG, and Copy picture for pasting with Ctrl+V.
- A suggested caption with the counts, years and the base map credit; the records as an Excel table (numbers as on the
  map) or as Darwin Core CSV for GBIF and biodiversity data centres.

Records
- Photos (all photos with a tag, or the selected ones; a photo moved on the map moves on every figure), points added
  by clicking the figure, and colleagues' tables (CSV, Excel). The import guesses the columns and reads degrees,
  degrees-minutes-seconds, Irish and British grid references (W 7570 6870, TQ 30 80, tetrads like W76K), ITM and Irish
  Grid eastings and northings, and shows the nearest town of the first rows so a wrong guess is seen at once.
- Study files (.plstudy): records, symbols and figures in one file for a colleague.

Library: schema 4 (studies, records, symbols, figures).

## 0.8.0 (23 Nov 2026): organise, verify, find places

Evidence (ideas from Sherloq, c2pa.net)
- A13 Copied area: finds clone stamp and copy-move edits by block matching; the Clone view marks the source in blue
  and the copy in orange.
- A14 Fits its camera: learns the picture sizes and JPEG tables of each camera from your untouched photos and from
  photos you mark as original; a photo that does not fit its camera gets a warning. Needs 3 or more references.
- A11 Content Credentials now verified with the c2pa library (c2pa-rs via c2pa.net) and the C2PA trust list:
  intact and trusted passes, intact but unknown signer warns, changed after signing fails.
- Inspector: Clone, Noise and Resampling maps and the JPEG tables (fingerprint, quality, markers).
- "What you know": mark a photo as original or edited. Settings shows how the checks did on your marked photos.
- Evidence package (zip): the original, SHA-256/SHA-1/MD5, all checks as JSON, Content Credentials, the PDF report
  and the forensic pictures.

Organise (ideas from Immich)
- Ratings (Ctrl+Alt+0 to 5), favourites (Ctrl+D), tags with suggestions, notes, albums, "On this day",
  "Confirmed by you" and a Countries list in the side bar. Search finds tags, notes and text in pictures.
- Stack similar copies under one tile with a "+N" badge.
- Group the list by day, month, country, camera, folder or result; choose columns; widths are remembered.
- Rename files by pattern ({date}, {time}, {town}, {country}, {camera}, {name}, {counter}) with a preview and undo (F2).
- Command palette (Ctrl+K), message history, large viewer (F11) with zoom, 1:1, loupe, rotate and
  brightness, contrast, channel, equalise and invert for looking (the file is never changed).

Places (ideas from geotagging tools)
- Find a place on the map, offline (GeoNames); favourite places.
- Photos without a location wait in a strip under the map: drag one onto the map to place it.
- Location history: camera clock offset (minutes and hours), the track and the proposed positions drawn on the map.
- Copies with the location written into the file, so other programs see it. Originals are never changed.
- Map export: KMZ with pictures for Google Earth, KML, and a web page (HTML, Leaflet).

Optional AI pack (offline, about 650 MB)
- Search by content: type what is in the picture (sparkle button or Ctrl+Shift+F).
- Place guess for photos without GPS (GeoCLIP): the three likeliest places with percent; "Use" saves it as
  estimated with a 25 km circle, never as GPS.
- Text in pictures read by Windows text recognition, so search finds it (Windows 10/11, no pack needed).

Library
- Back up and restore (a zip of the library, not the photos), open another library or a new empty one.
- Schema 3; older libraries are upgraded on first start.

Fixed
- The details panel was measured wider than it is shown, so the right edge of the cards was cut off.
- "1 warnings" now reads "1 warning".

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
