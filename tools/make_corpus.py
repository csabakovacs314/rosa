#!/usr/bin/env python3
"""Synthetic evaluation corpus for the authenticity checks.

20 "camera originals" (photo-like content with sensor noise, saved like a phone at quality 92,
full EXIF with GPS, size tags and an embedded preview) and six kinds of edit made from each:

  edit-resave    re-saved by an app at quality 80, metadata copied back (Software tag kept)
  edit-double    first saved at quality 70 (e.g. sent through a messenger), then saved at 95 with camera EXIF
  edit-splice    a patch from another, earlier-compressed photo pasted in, saved at 92 with camera EXIF
  edit-retouch   an area cloned over another (object removal), saved at 92, old EXIF and old preview kept
  edit-crop      cropped to 70 %, saved at 92, old EXIF size tags and old preview kept
  edit-resize    scaled to 60 %, saved at 92, old EXIF size tags and old preview kept

In every edit the Software tag still names the camera and the dates are unchanged: these are the
careful edits that metadata-only checks (A01, A02, A10) cannot see. The point is to measure the
new structure and pixel checks.

Usage: python tools/make_corpus.py [out_dir] [count]   (needs pillow, piexif, numpy)
"""
import io
import os
import sys

import numpy as np
import piexif
from PIL import Image, ImageDraw, ImageFilter

OUT = sys.argv[1] if len(sys.argv) > 1 else "corpus"
COUNT = int(sys.argv[2]) if len(sys.argv) > 2 else 20
W, H = 1600, 1200


def photo_like(seed):
    rng = np.random.default_rng(seed)
    y, x = np.mgrid[0:H, 0:W].astype(np.float32)
    base = np.zeros((H, W, 3), np.float32)
    sky = np.array(rng.uniform([90, 130, 180], [150, 190, 240]), np.float32)
    ground = np.array(rng.uniform([40, 70, 30], [120, 140, 90]), np.float32)
    horizon = H * rng.uniform(0.45, 0.7)
    t = np.clip((y - horizon) / 40 + 0.5, 0, 1)[..., None]
    base = sky * (1 - t) + ground * t
    base *= (1 - 0.25 * (y / H))[..., None]  # light falloff
    img = Image.fromarray(np.clip(base, 0, 255).astype(np.uint8))
    d = ImageDraw.Draw(img)
    for _ in range(rng.integers(6, 14)):  # buildings, trees, objects
        cx, cy = rng.uniform(0, W), rng.uniform(horizon - 300, H)
        w, h = rng.uniform(60, 300), rng.uniform(60, 400)
        col = tuple(int(c) for c in rng.integers(30, 220, 3))
        if rng.random() < 0.5:
            d.rectangle([cx, cy - h, cx + w, cy], fill=col)
        else:
            d.ellipse([cx, cy - h, cx + w, cy], fill=col)
    img = img.filter(ImageFilter.GaussianBlur(1.2))  # lens softness
    a = np.asarray(img).astype(np.float32)
    # texture and sensor noise, stronger in shadows
    texture = rng.normal(0, 1, (H // 4, W // 4)).astype(np.float32)
    texture = np.asarray(Image.fromarray(texture).resize((W, H), Image.BICUBIC))
    a += texture[..., None] * 6
    a += rng.normal(0, 2.5, a.shape) * (1.4 - a / 255)
    return Image.fromarray(np.clip(a, 0, 255).astype(np.uint8))


def rational(v, den=100):
    return (int(round(v * den)), den)


def dms(v):
    v = abs(v)
    d = int(v)
    m = int((v - d) * 60)
    s = (v - d - m / 60) * 3600
    return ((d, 1), (m, 1), (int(round(s * 1000)), 1000))


def camera_exif(img, seed, size=None, thumb_src=None):
    rng = np.random.default_rng(seed + 1000)
    lat, lon = rng.uniform(40, 56), rng.uniform(-9, 15)
    w, h = size or img.size
    hour = int(rng.integers(8, 19))
    t = io.BytesIO()
    th = (thumb_src or img).copy()
    th.thumbnail((160, 120))
    th.save(t, "JPEG", quality=85)
    zeroth = {piexif.ImageIFD.Make: b"Google", piexif.ImageIFD.Model: b"Pixel 8",
              piexif.ImageIFD.Software: b"HDR+ 1.0.641377693d",
              piexif.ImageIFD.DateTime: f"2026:06:{seed % 28 + 1:02d} {hour:02d}:10:00".encode()}
    exif = {piexif.ExifIFD.DateTimeOriginal: f"2026:06:{seed % 28 + 1:02d} {hour:02d}:10:00".encode(),
            piexif.ExifIFD.OffsetTimeOriginal: b"+01:00",
            piexif.ExifIFD.PixelXDimension: w, piexif.ExifIFD.PixelYDimension: h}
    gps = {piexif.GPSIFD.GPSLatitudeRef: b"N", piexif.GPSIFD.GPSLatitude: dms(lat),
           piexif.GPSIFD.GPSLongitudeRef: b"E" if lon >= 0 else b"W", piexif.GPSIFD.GPSLongitude: dms(lon),
           piexif.GPSIFD.GPSDateStamp: f"2026:06:{seed % 28 + 1:02d}".encode(),
           piexif.GPSIFD.GPSTimeStamp: ((hour - 1, 1), (10, 1), (1, 1))}
    return piexif.dump({"0th": zeroth, "Exif": exif, "GPS": gps,
                        "1st": {piexif.ImageIFD.Compression: 6}, "thumbnail": t.getvalue()})


def jpeg_roundtrip(img, q):
    b = io.BytesIO()
    img.save(b, "JPEG", quality=q)
    b.seek(0)
    return Image.open(b).convert("RGB")


def main():
    os.makedirs(OUT, exist_ok=True)
    for i in range(COUNT):
        seed = 100 + i
        orig = photo_like(seed)
        ex = camera_exif(orig, seed)
        orig.save(os.path.join(OUT, f"orig_{i:02d}.jpg"), "JPEG", quality=92, exif=ex)
        on_disk = Image.open(os.path.join(OUT, f"orig_{i:02d}.jpg")).convert("RGB")
        rng = np.random.default_rng(seed + 5000)

        # re-saved by an app at 80, metadata copied back
        on_disk.save(os.path.join(OUT, f"edit-resave_{i:02d}.jpg"), "JPEG", quality=80, exif=ex)

        # first compressed at 70, then saved at 95 as if straight from the camera
        jpeg_roundtrip(orig, 70).save(os.path.join(OUT, f"edit-double_{i:02d}.jpg"), "JPEG", quality=95,
                                      exif=camera_exif(orig, seed))

        # splice: patch from another photo that had been compressed at 60
        donor = jpeg_roundtrip(photo_like(seed + 77), 60)
        pw, ph = int(W * 0.3), int(H * 0.3)
        sx, sy = int(rng.uniform(0, W - pw)), int(rng.uniform(0, H - ph))
        spliced = on_disk.copy()
        spliced.paste(donor.crop((sx, sy, sx + pw, sy + ph)), (int(rng.uniform(0, W - pw)), int(rng.uniform(0, H - ph))))
        spliced.save(os.path.join(OUT, f"edit-splice_{i:02d}.jpg"), "JPEG", quality=92, exif=ex)

        # retouch: clone one area over another, old EXIF and old preview kept
        rw, rh = int(W * 0.22), int(H * 0.22)
        src = (int(rng.uniform(0, W - rw)), int(rng.uniform(H * 0.5, H - rh)))
        dst = (int(rng.uniform(0, W - rw)), int(rng.uniform(0, H * 0.5 - rh)))
        retouched = on_disk.copy()
        retouched.paste(on_disk.crop((src[0], src[1], src[0] + rw, src[1] + rh)), dst)
        retouched.save(os.path.join(OUT, f"edit-retouch_{i:02d}.jpg"), "JPEG", quality=92, exif=ex)

        # crop to 70 %, old EXIF (size tags and preview) kept
        cw, ch = int(W * 0.7), int(H * 0.55)
        cx, cy = int(rng.uniform(0, W - cw)), int(rng.uniform(0, H - ch))
        on_disk.crop((cx, cy, cx + cw, cy + ch)).save(os.path.join(OUT, f"edit-crop_{i:02d}.jpg"), "JPEG",
                                                       quality=92, exif=ex)

        # resize to 60 %, old EXIF kept
        on_disk.resize((int(W * 0.6), int(H * 0.6)), Image.LANCZOS).save(
            os.path.join(OUT, f"edit-resize_{i:02d}.jpg"), "JPEG", quality=92, exif=ex)
    print(f"{COUNT} originals and {COUNT * 6} edits written to {os.path.abspath(OUT)}")


if __name__ == "__main__":
    main()
