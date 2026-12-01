# Cleaning up photos and field days (0.16.4)

## Why
Csaba wanted to clean up test photos and reached for "New empty library...", which opened a Windows Save box in
Documents. Removing things exists but is hidden (Remove from library only after selecting photos, Forget keeps the
photos and copies, Settings > Storage > Library > Delete). ROSA is used by botanists who are not technical:
cleaning up must be found where they look, say plainly what goes, and be recoverable.

## Goals
- Delete a field day with its photos and ROSA's copies in one step.
- Remove selected photos from ROSA from a visible place.
- Start over with an empty library from one plain button, with a backup made first.
- Keep library files (open another, new empty, default, recent) out of the way.

## Non-goals and anti-goals
- No change to originals outside ROSA's folders (phone, Drive, folders the user picked).
- No permanent deletion of copies without a way back: copies go to the Recycle Bin.
- Not: named libraries managed by ROSA (option 3), a practice library (option 2).

## Approaches considered
1. Clean up where people look (chosen): Delete field day, a visible Remove, Start over, library files under "More".
2. A practice library thrown away with one button: helps testing only.
3. Named libraries without file boxes: solves several libraries, not cleaning up.

## Design
- **Delete field day...** replaces "Forget..." in the Field days list, and is on the field day screen. One question
  with counts: the field day leaves ROSA; photos ROSA copied for it leave the library and their files go to the
  Recycle Bin; photos that were in the library before stay; records in studies stay.
- **Remove from ROSA**: the library's "Remove from library" is renamed and shown in the list's right-click menu and in
  the toolbar while photos are selected (Delete key and Ctrl+Z as before). Files are not changed.
- **Start over with an empty library...** in Settings > Library: saves a backup zip to Documents\ROSA backups first,
  then (after ROSA closes) deletes the library, field day copies and thumbnails, and starts ROSA again.
- **More library options** (closed by default): Open another library, New empty library, Default library, recent
  libraries. New empty library over an existing file now really starts empty.
- **Storage** lists restored backup libraries (library-restored-*.db) so they can be deleted.
- English and Spanish; tests; guides.

## Left to the builder
Exact placement of buttons within the existing layouts; wording within the glossary.
