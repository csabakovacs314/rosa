#!/usr/bin/env python3
"""Generate the synthetic sample photo set used by the tests and for a first try of the app.

Every file is made up: plain drawings with hand-written EXIF/XMP data that imitate
phone and camera photos, edited photos, stripped photos and screenshots.
Real photos from real phones are still needed for Phase 0 (see README).

Usage:  python tools/make_samples.py [output_dir]      (default: samples/)
Needs:  pip install pillow piexif pillow-heif
"""
import io
import os
import sys
from fractions import Fraction

import piexif
from PIL import Image, ImageDraw

try:
    import pillow_heif
    pillow_heif.register_heif_opener()
    HAVE_HEIF = True
except ImportError:  # HEIC sample is skipped without pillow-heif
    HAVE_HEIF = False

OUT = sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(__file__), "..", "samples")


def rational(value, max_den=1000000):
    f = Fraction(value).limit_denominator(max_den)
    return (f.numerator, f.denominator)


def dms(deg):
    deg = abs(deg)
    d = int(deg)
    m_full = (deg - d) * 60
    m = int(m_full)
    s = (m_full - m) * 60
    return ((d, 1), (m, 1), rational(round(s, 4), 10000))


def gps_ifd(lat, lon, date, time, alt=None, direction=None, h_error=None):
    g = {
        piexif.GPSIFD.GPSVersionID: (2, 3, 0, 0),
        piexif.GPSIFD.GPSLatitudeRef: b"N" if lat >= 0 else b"S",
        piexif.GPSIFD.GPSLatitude: dms(lat),
        piexif.GPSIFD.GPSLongitudeRef: b"E" if lon >= 0 else b"W",
        piexif.GPSIFD.GPSLongitude: dms(lon),
        piexif.GPSIFD.GPSDateStamp: date.encode(),
        piexif.GPSIFD.GPSTimeStamp: tuple((int(x), 1) for x in time.split(":")),
    }
    if alt is not None:
        g[piexif.GPSIFD.GPSAltitudeRef] = 0 if alt >= 0 else 1
        g[piexif.GPSIFD.GPSAltitude] = rational(abs(alt), 100)
    if direction is not None:
        g[piexif.GPSIFD.GPSImgDirectionRef] = b"T"
        g[piexif.GPSIFD.GPSImgDirection] = rational(direction, 100)
    if h_error is not None:
        g[31] = rational(h_error, 100)  # GPSHPositioningError
    return g


def exif_bytes(make=None, model=None, software=None, taken=None, modified=None, offset=None,
               gps=None, lens=None, thumb=None):
    zeroth, exif = {}, {}
    if make:
        zeroth[piexif.ImageIFD.Make] = make.encode()
    if model:
        zeroth[piexif.ImageIFD.Model] = model.encode()
    if software:
        zeroth[piexif.ImageIFD.Software] = software.encode()
    if modified or taken:
        zeroth[piexif.ImageIFD.DateTime] = (modified or taken).encode()
    if taken:
        exif[piexif.ExifIFD.DateTimeOriginal] = taken.encode()
        exif[piexif.ExifIFD.DateTimeDigitized] = taken.encode()
    if offset:
        exif[piexif.ExifIFD.OffsetTimeOriginal] = offset.encode()
        exif[piexif.ExifIFD.OffsetTime] = offset.encode()
    if lens:
        exif[piexif.ExifIFD.LensModel] = lens.encode()
    d = {"0th": zeroth, "Exif": exif, "GPS": gps or {}, "1st": {}, "thumbnail": None}
    if thumb is not None:
        d["1st"] = {piexif.ImageIFD.Compression: 6}
        d["thumbnail"] = thumb
    return piexif.dump(d)


def scene(w, h, sky, ground, label):
    img = Image.new("RGB", (w, h), sky)
    dr = ImageDraw.Draw(img)
    dr.rectangle([0, int(h * 0.62), w, h], fill=ground)
    dr.ellipse([int(w * 0.70), int(h * 0.10), int(w * 0.84), int(h * 0.29)], fill=(255, 236, 150))
    for i in range(6):
        x = int(w * (0.08 + i * 0.13))
        dr.rectangle([x, int(h * 0.38), x + int(w * 0.08), int(h * 0.62)], fill=(120 + i * 12, 110, 100))
    dr.text((20, h - 40), "SYNTHETIC SAMPLE: " + label, fill=(255, 255, 255))
    return img


def jpeg_thumb(img, crop=None):
    t = img.crop(crop) if crop else img.copy()
    t.thumbnail((160, 120))
    buf = io.BytesIO()
    t.save(buf, "JPEG", quality=80)
    return buf.getvalue()


def insert_xmp(path, xmp_xml):
    """Insert an XMP APP1 segment right after the JPEG SOI marker."""
    with open(path, "rb") as f:
        data = f.read()
    assert data[:2] == b"\xff\xd8"
    payload = b"http://ns.adobe.com/xap/1.0/\x00" + xmp_xml.encode("utf-8")
    seg = b"\xff\xe1" + (len(payload) + 2).to_bytes(2, "big") + payload
    with open(path, "wb") as f:
        f.write(data[:2] + seg + data[2:])


def insert_segment(path, marker, payload):
    """Insert an APPn segment right after SOI."""
    with open(path, "rb") as f:
        data = f.read()
    seg = bytes([0xFF, marker]) + (len(payload) + 2).to_bytes(2, "big") + payload
    with open(path, "wb") as f:
        f.write(data[:2] + seg + data[2:])


def cbor_text(s):
    b = s.encode()
    assert len(b) < 256
    return (bytes([0x60 + len(b)]) if len(b) < 24 else bytes([0x78, len(b)])) + b


def minimal_c2pa():
    """Not a valid signed manifest: just enough structure for the reader (JP header, jumb box, c2pa label, CBOR texts)."""
    claim = (b"\xa2" + cbor_text("claim_generator") + cbor_text("LEICA M11-P c2pa-rs/0.32") +
             cbor_text("actions") + b"\x81\xa1" + cbor_text("action") + cbor_text("c2pa.created"))
    label = b"jumd" + b"c2pa\x00" * 0 + b"\x63\x32\x70\x61\x00\x11\x00\x10\x80\x00\x00\xaa\x00\x38\x9b\x71\x03c2pa\x00"
    body = label + claim
    box = (len(body) + 8).to_bytes(4, "big") + b"jumb" + body
    return b"JP" + b"\x00\x01" + b"\x00\x00\x00\x01" + box


def xmp_packet(body_attrs="", body_inner=""):
    return (
        '<?xpacket begin="﻿" id="W5M0MpCehiHzreSzNTczkc9d"?>'
        '<x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">'
        '<rdf:Description rdf:about="" xmlns:xmp="http://ns.adobe.com/xap/1.0/" '
        'xmlns:xmpMM="http://ns.adobe.com/xap/1.0/mm/" '
        'xmlns:stEvt="http://ns.adobe.com/xap/1.0/sType/ResourceEvent#" '
        'xmlns:Iptc4xmpExt="http://iptc.org/std/Iptc4xmpExt/2008-02-29/" '
        + body_attrs + ">" + body_inner +
        "</rdf:Description></rdf:RDF></x:xmpmeta><?xpacket end=\"w\"?>"
    )


def save_jpeg(name, img, exif):
    path = os.path.join(OUT, name)
    os.makedirs(os.path.dirname(path), exist_ok=True)
    if exif:
        img.save(path, "JPEG", quality=90, exif=exif)
    else:
        img.save(path, "JPEG", quality=85)
    return path


def main():
    os.makedirs(OUT, exist_ok=True)

    # 1. Phone photo with full, consistent GPS (Dublin)
    img = scene(1600, 1200, (135, 180, 230), (70, 120, 60), "phone_dublin")
    save_jpeg("phone_dublin.jpg", img, exif_bytes(
        "Google", "Pixel 8", "HDR+ 1.0.641377693d", "2026:10:14 10:12:00", None, "+01:00",
        gps_ifd(53.34981, -6.26031, "2026:10:14", "09:12:03", alt=12.4, direction=245.0, h_error=8.0),
        lens="Pixel 8 back camera", thumb=jpeg_thumb(img)))

    # 2. iPhone HEIC with GPS (Dublin)
    if HAVE_HEIF:
        img = scene(1600, 1200, (150, 190, 235), (80, 125, 70), "phone_dublin_2")
        ex = exif_bytes("Apple", "iPhone 15", "18.1", "2026:10:14 10:15:00", None, "+01:00",
                        gps_ifd(53.34410, -6.26750, "2026:10:14", "09:15:01", alt=9.0, h_error=5.0))
        img.save(os.path.join(OUT, "phone_dublin_2.heic"), format="HEIF", exif=ex, quality=80)

    # 3. Edited in Photoshop 3 days later, XMP history, different thumbnail crop (Vienna)
    img = scene(1600, 1200, (160, 170, 200), (90, 90, 90), "edited_photoshop_vienna")
    path = save_jpeg("edited_photoshop_vienna.jpg", img, exif_bytes(
        "Apple", "iPhone 14", "Adobe Photoshop 26.1 (Windows)", "2026:07:23 11:02:00",
        "2026:07:26 20:41:00", "+02:00",
        gps_ifd(48.20817, 16.37382, "2026:07:23", "09:02:02", alt=171.0),
        thumb=jpeg_thumb(img, crop=(0, 0, 900, 675))))
    insert_xmp(path, xmp_packet(
        'xmp:CreatorTool="Adobe Photoshop 26.1 (Windows)" xmp:ModifyDate="2026-07-26T20:41:00+02:00"',
        "<xmpMM:History><rdf:Seq>"
        '<rdf:li stEvt:action="saved" stEvt:softwareAgent="Adobe Photoshop 26.1 (Windows)" '
        'stEvt:when="2026-07-26T20:41:00+02:00" stEvt:changed="/"/>'
        "</rdf:Seq></xmpMM:History>"))

    # 4. Edited in Snapseed 2 days later (Porto)
    img = scene(1600, 1200, (170, 200, 230), (110, 140, 80), "snapseed_porto")
    save_jpeg("snapseed_porto.jpg", img, exif_bytes(
        "Google", "Pixel 7", "Snapseed 2.0", "2026:09:13 09:15:44", "2026:09:15 18:03:10", "+01:00",
        gps_ifd(41.14961, -8.61099, "2026:09:13", "08:15:45", alt=92.0, h_error=8.0)))

    # 5. Sent through a messaging app: all metadata removed
    img = scene(1280, 960, (140, 175, 210), (60, 100, 60), "whatsapp_stripped")
    save_jpeg("whatsapp_stripped.jpg", img, None)

    # 6. GPS time and camera time disagree by 3 h 17 min, no time zone tag (Lisbon)
    img = scene(1600, 1200, (200, 170, 140), (150, 120, 90), "gps_time_mismatch_lisbon")
    save_jpeg("gps_time_mismatch_lisbon.jpg", img, exif_bytes(
        "samsung", "SM-S921B", "S921BXXU3AXK1", "2026:09:12 18:30:22", None, None,
        gps_ifd(38.71390, -9.13960, "2026:09:12", "15:13:22", alt=45.0)))

    # 7. Camera without time zone tag, but GPS time differs by exactly one hour (Galway)
    img = scene(1600, 1067, (120, 160, 210), (60, 110, 70), "tz_no_offset_galway")
    save_jpeg("tz_no_offset_galway.jpg", img, exif_bytes(
        "SONY", "ILCE-7M4", "ILCE-7M4 v3.01", "2026:08:02 14:40:10", None, None,
        gps_ifd(53.27066, -9.05679, "2026:08:02", "13:40:09", alt=20.0),
        lens="FE 24-70mm F2.8 GM II"))

    # 8. Camera photo with no GPS at all
    img = scene(1600, 1067, (110, 130, 170), (50, 70, 50), "camera_no_gps")
    save_jpeg("camera_no_gps.jpg", img, exif_bytes(
        "Canon", "Canon EOS R6", "Firmware Version 1.8.2", "2026:06:21 19:45:00", None, "+01:00",
        lens="RF24-105mm F4 L IS USM"))

    # 9. Southern and western hemisphere (Rio de Janeiro)
    img = scene(1600, 1200, (100, 170, 240), (220, 200, 150), "southern_rio")
    save_jpeg("southern_rio.jpg", img, exif_bytes(
        "Apple", "iPhone 13", "17.6.1", "2026:03:05 16:20:00", None, "-03:00",
        gps_ifd(-22.90680, -43.17290, "2026:03:05", "19:20:01", alt=5.0)))

    # 10. Image declared as AI generated (IPTC Digital Source Type)
    img = scene(1024, 1024, (180, 140, 220), (90, 60, 120), "ai_marker")
    path = save_jpeg("ai_marker.jpg", img, exif_bytes(software="Example Image Generator 1.0"))
    insert_xmp(path, xmp_packet(
        'xmp:CreatorTool="Example Image Generator 1.0" '
        'Iptc4xmpExt:DigitalSourceType="http://cv.iptc.org/newscodes/digitalsourcetype/trainedAlgorithmicMedia"'))

    # 11. Screenshot (PNG, no camera data)
    img = Image.new("RGB", (1080, 2400), (245, 245, 245))
    ImageDraw.Draw(img).text((40, 40), "SYNTHETIC SAMPLE: screenshot", fill=(20, 20, 20))
    img.save(os.path.join(OUT, "screenshot.png"), "PNG")

    # 12. WebP in a subfolder, to test folder import (Kinsale)
    img = scene(1600, 1200, (130, 175, 225), (60, 115, 80), "nested_kinsale")
    os.makedirs(os.path.join(OUT, "trip"), exist_ok=True)
    img.save(os.path.join(OUT, "trip", "nested_kinsale.webp"), "WEBP", quality=80, exif=exif_bytes(
        "Google", "Pixel 8", "HDR+ 1.0.641377693d", "2026:08:16 12:05:30", None, "+01:00",
        gps_ifd(51.70590, -8.52220, "2026:08:16", "11:05:31", alt=3.0)))

    # 13. Portrait photo stored sideways with an EXIF orientation flag (6 = rotate 90 clockwise to view)
    img = scene(1600, 1200, (140, 185, 225), (80, 120, 70), "rotated_portrait")
    d = ImageDraw.Draw(img)
    # An arrow that points to the top of the scene once the viewer applies the rotation
    d.polygon([(200, 600), (420, 480), (420, 720)], fill=(200, 30, 30))
    d.rectangle([420, 560, 700, 640], fill=(200, 30, 30))
    ex = piexif.load(exif_bytes("Google", "Pixel 8", "HDR+ 1.0.641377693d", "2026:05:02 15:20:00", None, "+01:00",
                                gps_ifd(52.65410, -7.24480, "2026:05:02", "14:20:01", alt=60.0)))
    ex["0th"][piexif.ImageIFD.Orientation] = 6
    save_jpeg("rotated_portrait.jpg", img, piexif.dump(ex))

    # 14. A second shot on exactly the same spot as phone_dublin.jpg (map groups must not split it)
    img = scene(1600, 1200, (135, 182, 232), (72, 122, 62), "phone_dublin_burst")
    save_jpeg("phone_dublin_burst.jpg", img, exif_bytes(
        "Google", "Pixel 8", "HDR+ 1.0.641377693d", "2026:10:14 10:12:02", None, "+01:00",
        gps_ifd(53.34981, -6.26031, "2026:10:14", "09:12:04", alt=12.4, direction=245.0, h_error=8.0)))

    # 15-18: careful edits that keep the camera metadata (made like the evaluation corpus)
    sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
    import make_corpus as mc
    base = mc.photo_like(7)
    ex = mc.camera_exif(base, 7)
    path = os.path.join(OUT, "camera_original_noisy.jpg")
    base.save(path, "JPEG", quality=92, exif=ex)
    on_disk = Image.open(path).convert("RGB")
    donor = mc.jpeg_roundtrip(mc.photo_like(77), 60)
    spliced = on_disk.copy()
    spliced.paste(donor.crop((200, 300, 680, 660)), (900, 150))
    spliced.save(os.path.join(OUT, "spliced_patch.jpg"), "JPEG", quality=92, exif=ex)
    on_disk.crop((101, 203, 101 + 1120, 203 + 660)).save(os.path.join(OUT, "cropped_stale_exif.jpg"), "JPEG",
                                                          quality=92, exif=ex)
    mc.jpeg_roundtrip(base, 70).save(os.path.join(OUT, "double_saved.jpg"), "JPEG", quality=95,
                                     exif=mc.camera_exif(base, 7))
    # 0.8.0: an area copied inside the same photo (clone stamp), block aligned and with a fresh preview,
    # so only the copy-move check (A13) can see it
    cloned = on_disk.copy()
    cloned.paste(on_disk.crop((200, 560, 200 + 240, 560 + 200)), (840, 96))
    cloned.save(os.path.join(OUT, "cloned_area.jpg"), "JPEG", quality=92, exif=mc.camera_exif(base, 7, thumb_src=cloned))

    # 19. Photoshop resource block (APP13) although the Software tag names a camera
    img = scene(1200, 900, (150, 180, 210), (90, 120, 80), "photoshop_block")
    path = save_jpeg("photoshop_block.jpg", img, exif_bytes(
        "Canon", "Canon EOS R6", "Firmware Version 1.8.2", "2026:04:11 12:00:00", None, "+01:00"))
    insert_segment(path, 0xED, b"Photoshop 3.0\x008BIM\x04\x04\x00\x00\x00\x00\x00\x00")

    # 20. Content Credentials (C2PA) block: a minimal JUMBF box with a manifest that lists actions
    img = scene(1200, 900, (140, 170, 220), (70, 110, 70), "content_credentials")
    path = save_jpeg("content_credentials.jpg", img, exif_bytes(
        "Leica Camera AG", "LEICA M11-P", "1.2.0", "2026:03:21 10:30:00", None, "+01:00"))
    insert_segment(path, 0xEB, minimal_c2pa())

    # Not a photo: must be skipped by the importer
    with open(os.path.join(OUT, "readme_not_a_photo.txt"), "w") as f:
        f.write("This file is not a photo and must be skipped.\n")

    print("Samples written to", os.path.abspath(OUT), "(HEIC included)" if HAVE_HEIF else "(HEIC skipped)")


if __name__ == "__main__":
    main()
