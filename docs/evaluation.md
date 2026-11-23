# How well do the checks work?

Measured with `PhotoLocator.exe --evaluate <folder>` on a synthetic corpus made by
`python tools/make_corpus.py corpus 20` (engine 0.2, PhotoLocator 0.3.0).

## The corpus

20 "camera originals": photo-like scenes with lens softness, texture and sensor noise, saved like a
phone (standard JPEG tables, quality 92) with full EXIF: make, model, dates, time zone, GPS, recorded
image size and an embedded preview. From each original, six careful edits were made. In every edit
the Software tag still names the camera and the dates are unchanged, so the metadata-only checks
(A01, A02, A10) cannot see them. That is on purpose: these tests measure the new checks.

| Edit | What was done |
|---|---|
| edit-resave | Opened and saved again by an app at quality 80, EXIF copied back |
| edit-double | First saved at quality 70 (as a messenger would), then saved at 95 with camera EXIF |
| edit-splice | A 30 % x 30 % patch from another photo (previously saved at 60) pasted in, saved at 92 |
| edit-retouch | An area cloned over another (object removal), saved at 92, old EXIF and preview kept |
| edit-crop | Cropped, saved at 92, old EXIF size tags and preview kept |
| edit-resize | Scaled to 60 %, saved at 92, old EXIF size tags and preview kept |

## Results

Share of files where a check warned or failed. For originals this is the false alarm rate,
for edits the detection rate.

| Group | Files | A04 preview | A05 compression | A06 double save | A07 pasted area | A08 size | Any of these | Verdict: edit signs or inconclusive |
|---|---|---|---|---|---|---|---|---|
| orig | 20 | 0 % | 0 % | 0 % | 0 % | 0 % | 0 % | 0 % |
| edit-crop | 20 | 100 % | 0 % | 0 % | 5 % | 100 % | 100 % | 100 % |
| edit-double | 20 | 0 % | 0 % | 100 % | 0 % | 0 % | 100 % | 100 % |
| edit-resave | 20 | 0 % | 100 % | 0 % | 0 % | 0 % | 100 % | 100 % |
| edit-resize | 20 | 0 % | 0 % | 0 % | 0 % | 100 % | 100 % | 100 % |
| edit-retouch | 20 | 100 % | 0 % | 0 % | 10 % | 0 % | 100 % | 100 % |
| edit-splice | 20 | 100 % | 0 % | 0 % | 90 % | 0 % | 100 % | 100 % |

Time: median 0.72 s per photo for all checks (1600 x 1200, one thread). Import runs 1 to 4 photos at once.

## How each threshold was chosen

| Check | Measure | Originals | Edits | Threshold |
|---|---|---|---|---|
| A04 | largest 8 x 8 area difference between preview and photo (0..255) | 5.2 to 9.1 | retouch 52.6 to 115, splice 49.3 to 116 | warn 28, fail 45 |
| A06 | dip in the recompression curve below the file's quality | 0 | 0.90 to 0.91 | 0.60 (flat 8 x 8 blocks left out) |
| A07 | share of the photo whose JPEG block grid is shifted | at most 2.3 % | splice median 7.1 % | 3 %, grid strength 1.3 |
| A05 | quality of standard tables, camera photos | 92 | resave 80 | below 88 |
| A08 | recorded size vs actual size | equal | crop: other shape; resize: same shape | crop fail, resize warn |

## What these numbers do not tell you

- The corpus is synthetic. Real phone photos have processing (sharpening, noise reduction, HDR) that these
  images do not. Expect lower detection and some false alarms on real photos, especially for A07
  (regular patterns such as tiles, fences or text can shift the block grid locally) and A06.
- A07 is sensitive: at grid strength 1.35 instead of 1.3, splice detection drops from 90 % to 60 %.
  That is why it only ever warns.
- A careful forger who also rewrites the embedded preview, keeps the quality at 92 and avoids shifting
  the block grid is not caught by any of these checks. GPS positions can always be faked.
- Content Credentials (A11) are read, not verified: the signature check needs the C2PA SDK.

Next step: run the same evaluation on real photos (originals from 3 or 4 phones and cameras, plus
edits made in Snapseed, Photoshop and a phone's own editor) and adjust the thresholds.

## Real photos: Csaba's library (0.5.0, 23 Nov 2026)

`PhotoLocator.exe --evaluate-library` on a copy of the real library (471 files: 317 PNG, 138 JPEG, 16 WebP).
Labels come from the metadata, which the pixel checks (A04 to A08) do not read: "edited" when an image editor
saved the file (A01 or A10 failed), "untouched" when the software, dates and history look like a camera's.
Only counts were collected; no file names, places or dates left the PC.

| Group | Files | A04 | A05 | A06 | A07 | A08 | Any pixel check |
|---|---|---|---|---|---|---|---|
| Edited (metadata) | 14 | 7 % (1) | 43 % (6) | 0 % (0) | 29 % (4) | 57 % (8) | 93 % (13) |
| Untouched (metadata) | 21 | 5 % (1) | 5 % (1) | 0 % (0) | 10 % (2) | 24 % (5) | 33 % (7) |

What the 7 flagged "untouched" photos show (from the check texts):
- 5 Xiaomi photos whose pixel size is not one the camera makes (for example 3012 x 4150 or 2963 x 3763 where the
  camera recorded 3072 x 4096). That is the signature of a crop or straighten in the phone's gallery, which keeps
  the camera's EXIF and software name. These are most likely real edits that the metadata label missed.
- 1 iPhone photo with a Photoshop resource block, resized to 1450 x 2016: processed, not straight from the phone.
- 1 Xiaomi photo whose embedded preview has another shape than the photo: also the sign of a crop.

So the "untouched" group is not clean, and its 33 % is an upper bound on false alarms, not the false alarm rate.
The honest summary: on real photos the pixel checks catch edits that the metadata does not show (crops in phone
galleries above all), and the remaining false alarm rate on genuinely untouched photos could not be measured
without someone confirming each photo. 35 usable camera JPEGs is a small sample: one photo is about 3 to 7
percentage points. Next step: Csaba confirms the 7 photos (they are in Needs attention), then the A07 grid
threshold and the A08 wording ("cropped or straightened") can be tuned on confirmed data.
