"""Pack the numeric fields of HYG v4.1 for StarPass. See HYG.LICENSE.txt."""
import csv
import hashlib
import heapq
import math
from pathlib import Path
import struct
import sys

source = Path(sys.argv[1])
if hashlib.sha256(source.read_bytes()).hexdigest() != "d9f69fd86bbf90a4e4d52b4c5c53eacfa6dfc0bfdef85bfd94f095e0bebe4ebd":
    raise ValueError("Expected hygdata_v41.csv from the revision in HYG.LICENSE.txt")

with source.open(encoding="utf-8", newline="") as catalog:
    bright = heapq.nsmallest(8000, (row for row in csv.DictReader(catalog) if row["id"] != "0" and row["mag"]),
                             key=lambda row: (float(row["mag"]), int(row["id"])))

def quantize(x, scale):
    return round(max(0, min(1, x)) * scale)

data = bytearray()
for row in bright:
    ra, dec = float(row["rarad"]), float(row["decrad"])
    # Signed normalized XYZ in the J2000 equatorial frame. Pack magnitude and B-V
    # in the positive half of W. Treat missing colour as neutral white.
    direction = (math.cos(dec)*math.cos(ra), math.cos(dec)*math.sin(ra), math.sin(dec))
    mag = quantize((float(row["mag"]) + 2) / 9, 255)
    bv = quantize((float(row["ci"] or ".45") + .4) / 2.4, 127)
    data.extend(struct.pack("<4h", *(round(c*32767) for c in direction), (mag << 7) | bv))

assert len(data) == 64000
(Path(__file__).resolve().parents[1] / "CommonGeoRenderer.Evergine" / "HYG-stars.bin").write_bytes(data)
print(f"{len(bright)} stars, {len(data)} bytes, magnitude {bright[0]['mag']} to {bright[-1]['mag']}")
