# Field work with ROSA

For ROSA 0.16.0. This guide covers a field day from phone to records: what to set up once, how to take the
photos, how to bring them in, and how to name the plants. It is written for anyone using ROSA on their own PC,
not only the person who set it up. A Spanish version is in [guia-de-campo.md](guia-de-campo.md).

**In short:** take several photos of each plant, upload them the usual way, then in ROSA open
**Home > Field days**, pick where the photos are and which day, press **Copy and scan**, and name the plants one
by one with the helper. **Add N plants to the study** turns them into records for a map.

---

## 1. Once, before the first field day

**a. The phone camera must save the location.**
- Android: the Camera app's settings, often called *Location tags* or *Save location*.
- iPhone: Settings > Privacy > Location Services > Camera > *While Using*.

**b. Decide how the photos get to the PC.** Any of these works:

| Way | What ROSA does |
|---|---|
| Google Drive, with *Drive for desktop* on the PC | Finds the Drive by its name and reads the folder directly. The best choice. |
| Google Drive, without Drive for desktop | **Download from Drive** opens drive.google.com. You download the folder, and ROSA takes the zip from Downloads by itself. |
| OneDrive, Dropbox, iCloud for Windows | Finds their folders by name. Their websites' zip downloads work with **Zip file...** |
| USB cable or SD card | A phone or camera that shows up with a DCIM folder is offered by name. |
| Any folder | **Folder on this PC...** |
| One photo or a few | **One or more photos...** |

Google Photos is not supported on purpose: photos downloaded from it through its interface for apps lose their
location.

**c. Do the upload check, once for each phone.** Phones and upload apps differ: some keep the location, some
remove it. Take one photo outdoors, upload it the way you will on field days, then in ROSA open
**Field days > Check one uploaded photo...** and choose that photo.
- *"Your upload keeps the location. Good to go."* means you are set.
- *"This photo arrived without a location."* means you should follow the numbered steps ROSA shows. On iPhone,
  the share sheet has **Options** at the top with a **Location** switch. On Android, uploading with the Google
  Drive app's **+** button or from the Files app usually keeps the original file.
- *"This photo has no camera data at all."* means it went through a chat app (WhatsApp, Messenger) or was saved
  as a copy. Upload the original file instead.

Never send field photos through chat apps or e-mail with "reduce size": that removes the location and the time.

**d. Plant recognition (optional, free).** Get a Pl@ntNet key at my.plantnet.org (500 identifications a day, one
free account per person). Paste it in **Settings > Licence and online services**. ROSA asks once before the first
upload. It sends only a smaller copy of the picture with all metadata removed: no location, date or camera.

**e. Settings > Field days (optional).**
- *Folder*: where the copies of field days go. The default is a `Field days` folder next to the library. Choose a
  bigger disk if you need to; field days copied before stay where they are.
- *"Field days opens the last field day instead of asking where the photos are"*: handy while you work through
  one field day over several evenings.

---

## 2. In the field

- **One plant, several photos, close together.** Take the habit, then a leaf, flower, fruit or bark, all within a
  few minutes and a few steps. ROSA treats photos taken within **3 minutes and 20 m** of each other as one plant.
  Up to 5 of them go to Pl@ntNet together, which identifies far better than a single photo.
- **Moving on.** A gap of **45 minutes or 500 m** starts a new stop. Stops help you find your way through a long
  day.
- **Two plants side by side.** Photograph them one after the other. If ROSA joins them into one plant, split them
  later with **Split here**.
- **GPS.** Outdoors, give the camera a few seconds after opening it, so the first photo has a good position. No
  mobile signal is needed: the phone records the position anyway.
- **Upload later** on Wi-Fi, as originals.

---

## 3. Back at the PC: bring the photos in

1. Upload the photos, or plug in the phone or SD card.
2. In ROSA: **Home > Open field days**. Also **Ctrl+K**, "Field days", or **Add photos** in Maps for papers.
3. The dialog first lists **Your field days** (saved ones: **Open** returns to one as you left it). Below it,
   under **A new field day: where are the photos?**, choose one of these:
   - a place ROSA found (Google Drive, OneDrive, Dropbox, iCloud, a phone or SD card),
   - **Folder on this PC...**, **One or more photos...**, **Zip file...** or **Photos already in ROSA**,
   - **Download from Drive**: download the field day's folder in the browser and wait. Large folders come as
     several zips, and ROSA takes all parts once the browser has finished. If your browser saves downloads
     somewhere else, use **Choose the zip myself...**
4. **Which field work?**
   - **Days with photos**: one button per day with its photo count. The newest day is already chosen.
   - **Dates**: one day, from and to, or all dates.
   - **Only in an area**: for a day with several sites. Pick a known place (favourite places, studies, earlier
     field days), press **Middle of these photos**, or type a latitude, a longitude and a distance. Photos
     without a location stay when taken within half an hour of one in the area.
   - With **Photos already in ROSA**: *"Only photos that are not a record of a study yet"*.
5. **Name** and **Recorder**. The recorder goes into each record as the recorder and the determiner.
6. Read the preview line (for example *"3 photos: all with location. 111 KB will be copied to this PC"*), then
   press **Copy and scan**.

What happens:
- The photos are copied **unchanged** (same bytes, same names) into `Field days\2026-10-14 Dublin\` and added to
  the library. ROSA never changes or deletes anything at the source.
- The street map of the day and the species GBIF has records of within 2 km are saved too, so the field day also
  works **without internet**. Only Pl@ntNet needs a connection.
- In a Drive or OneDrive folder that is online only, dates in file names (`PXL_20261121_...`,
  `IMG_20261121_...`, a `2026-11-21` folder) decide first, so photos of other days are not downloaded.

---

## 4. The field day screen: name the plants

**Left: the plants** in the order you took them, under their stops.
**Middle: the map**: grey circle = not named yet, green square = named, orange triangle = this plant.
**Whole day / this plant** switches between the day and 300 m around the plant.

**The photos of the plant**, each with the organ it shows (leaf, flower, fruit, bark, or auto for a whole
plant). Setting the organ helps Pl@ntNet. Use **Split here** or **Join with the plant before** when the grouping is wrong.

**The identification helper** (right). It gives suggestions only, and you decide:
- **Ask Pl@ntNet (all photos of this plant)**: up to 5 photos in one request, with Pl@ntNet's score in percent
  and its reference pictures beside yours for comparison.
- **Seen here before (your records)**: your own named photos and records. *"This stand"* means within 50 m;
  otherwise within 1 km.
- **Recorded within 2 km (GBIF)**: species with published records near the field day, most records first. Use
  it as a hint for what is likely, not as an identification.
- An **invasive badge** (icon and text) shows on a name or suggestion that is on a list for this place: the EU
  list, the country's GRIIS list, Ireland's 2013 lists, or your own lists.

**The Identify window** (new in 0.16.1). Press **I**, double-click a plant, or click **Identify...** above its
photos: a window of its own opens at about 90 % of the screen (it remembers its size and place, and can go to a
second monitor). It has:
- your photo large, with zoom (**+**, **-**, **0** to fit) and a loupe (**L**), and the plant's photos with their organs;
- Pl@ntNet's suggestions as cards: family, common names, the score in percent, the invasive badge for this place,
  *seen here before* in your own records, *recorded nearby* in GBIF, and the **GBIF species page**;
- bigger reference pictures: **click one to put it next to your photo**, Esc to end the comparison;
- the same decisions and keys as the screen (Enter, 1 to 9, U, S, X, Ctrl+Z). **J** and **K** move to the next
  and previous plant, and the field day screen follows. **Esc** closes the window; your decisions are already saved.

The side panel stays as it is for quick decisions.

**Decide**, with the mouse or the keyboard. You can also type a name in the **Species** box (the plant list
answers after three letters):

| Button | Key | Effect |
|---|---|---|
| Use | Enter, or 1 to 9 for a Pl@ntNet suggestion | Names the plant. The name goes onto its photos too. |
| Uncertain (cf.) | U | Names it as a best guess. The record gets the qualifier "cf.". |
| Same as before | S | Same name as the previous plant. |
| Not a record | X | Skips it (a duplicate, a habitat photo, a mistake). |
| Undo | Ctrl+Z | Undoes the last decision. |
| | J / K | Next / previous plant. |
| Identify... | I | Opens the large Identify window. |

**Other buttons**
- **Why?**: next to the yellow line about photos without a location. ROSA reads the first such photo again and
  says what happened: *the camera did not save a location* (the file has no GPS section at all: the camera's
  location setting is off) or *the upload removed the location* (an empty GPS section). It gives the steps for
  the phone that took it: Xiaomi, Redmi and POCO (Camera, menu, Settings, **Save location info**, off on a new
  phone), Samsung (**Location tags**), Pixel (**Save location**), Huawei, OnePlus, Motorola, iPhone, and the
  Android location permission for the camera (*Allow only while using the app*, Precise location on).
- **Place them...**: photos without a location. ROSA selects them in the library, where **Find
  locations** places them from a phone timeline or GPX track of the day, or you place them by hand on the map.
- **Add photos...**: one photo or a few, chosen by hand (for example one copied from the phone later). They are
  copied into the field day and join the plant they were taken at, or become new plants. Dropping photos on the
  screen does the same.
- **Check for new photos**: adds photos uploaded later to the same folder.
- **Open the folder**: shows the copied photos in Explorer.
- **New field day...**: back to the dialog.

**Add N plants to the study** (top right, with the study box beside it) makes one record per named plant that has
a location. Each record keeps the recorder, "cf." for best guesses, *how the name was found* (for example
"Pl@ntNet 87 %, checked" or "Seen here before") and the field day's name. Plants already added are not added twice.

---

## 5. From records to the paper

Open the study in **Maps for papers** (Ctrl+4):
- **Name the species...** for any group that is not a valid plant name yet.
- **Get published records (GBIF)**: what was already known, as grey dots, and the distance from each of your
  records to the nearest published one. "Not in GBIF" is not the same as new.
- **Over time**: a year slider and Play. Save as an animated GIF or an MP4 video.
- **Monitoring**: present, treated or no longer found for each record, and revisits of the same stand.
- **Save**: the figure (PNG, PDF, SVG, or copied for Word and Google Docs), Excel and Darwin Core (with
  *identificationQualifier* "cf." and *identificationRemarks*), voucher sheets (one PDF page per record), and
  **Everything for the paper** (one zip with the figure, caption, methods paragraph, tables, voucher sheets and
  credits).

---

## 6. Colleagues on their own PCs

- `ROSA-Setup-x.y.z.exe` installs ROSA for one user, without admin rights. `app\Rosa.exe` runs without
  installing.
- Each person needs their own Pl@ntNet key (one free account per person).
- Drive for desktop is not needed: use **Download from Drive**.
- Studies travel as `.rosastudy` files, and colleagues' tables (CSV, Excel, grid references) can be imported into
  a study.
- **Language.** ROSA speaks English or Spanish: the installer asks, and **Settings > Language · Idioma** changes
  it (ROSA restarts). Figures, captions, the methods paragraph, Excel tables and voucher sheets have their own
  language there, so a Spanish interface can still make an English paper, and the other way round.

---

**Cleaning up.** Test photos or a field day you do not need:
- a field day with its photos: **Delete field day...** on its screen (or **Delete...** in the Field days list). The
  copies go to the Recycle Bin; records in studies stay;
- a few photos: select them in the library and click **Remove from ROSA** in the toolbar (or press Delete, or
  right-click). Ctrl+Z puts them back;
- everything: Settings > Library > **Start over with an empty library...**. A backup is saved first to
  Documents\ROSA backups.

Your own photo files, on the phone, in Google Drive or in folders you chose, are never deleted by these.

**Space on this PC.** Settings > **Storage on this PC** shows what ROSA keeps (map tiles, thumbnails, the plant list,
the AI pack, field day copies, the library) with sizes, and deletes each part or everything. It always says first what
will happen. Your photo files elsewhere are never deleted there.

## 7. When something goes wrong

| What you see | What to do |
|---|---|
| Photos arrive without a location | Click **Why?** on the field day screen, or run the upload check (section 1c), and follow its steps. Place the missing ones with **Place them...** or a GPX track. |
| "Sharing removed the location and the phone's details" | The phone's privacy option for sharing is on. Xiaomi, Redmi and POCO: in the Gallery's share screen turn off **Remove location info**. Or copy the photos with a USB cable (File transfer, DCIM, Camera), or upload them from inside the Drive app with **+** and **Upload**. |
| "The species recorded nearby need a location" | No photo of the field day has a location yet, so GBIF cannot be asked. It is not an internet problem. |
| The zip is not picked up | Wait until the browser shows the download as finished, or use **Choose the zip myself...** |
| Two plants are joined, or one plant is split | **Split here** / **Join with the plant before**. |
| "Plant recognition needs your own free Pl@ntNet key" | Settings > Licence and online services. |
| Pl@ntNet's daily limit is reached | It resets the next day. The other helper sources still work. |
| Wrong day or area chosen | **Change source**, or **Cancel** (Esc) before **Copy and scan**: nothing has changed yet. Afterwards, **Delete...** (or **Delete field day...** on its screen) removes the field day and the photos copied for it; the copies go to the Recycle Bin. Records in studies stay. |

## Not built yet

These are not in ROSA yet: drawing the area on a map, adding a GPX track inside the dialog, "Ask a colleague"
about a plant, and a queue for Pl@ntNet requests made while offline.
