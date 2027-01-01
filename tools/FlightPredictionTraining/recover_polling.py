"""Recover only intact polling JSON entries from an interrupted local recording.
Writes a separate ZIP in the specified work directory. Never edits the original.
"""
from pathlib import Path
import argparse
import json
import struct
import zipfile
import zlib


def recover(source, folder):
    folder.mkdir(parents=True, exist_ok=True)
    count = 0
    with source.open("rb") as stream, zipfile.ZipFile(folder / source.name, "x", zipfile.ZIP_DEFLATED) as out:
        while len(header := stream.read(30)) == 30:
            magic, version, flags, method, time, date, crc, size, raw_size, n, extra = struct.unpack("<4s5H3I2H", header)
            if magic != b"PK\x03\x04" or flags & 9 or not size:
                break
            name = stream.read(n).decode()
            stream.seek(extra, 1)
            if not name.startswith("polling/") or not name.endswith(".json"):
                stream.seek(size, 1)
                continue
            data = stream.read(size)
            if len(data) < size:
                break
            if method == 8:
                data = zlib.decompress(data, -15)
            if len(data) != raw_size or zlib.crc32(data) != crc:
                raise ValueError(name)
            json.loads(data)
            out.writestr(name, data)
            count += 1
    print(source.name, count, "complete polling records recovered")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("folder", type=Path)
    args = parser.parse_args()
    recover(args.source, args.folder)
