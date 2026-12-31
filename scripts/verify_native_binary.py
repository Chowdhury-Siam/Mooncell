"""Reject truncated or wrong-architecture native cache entries before packaging."""
import struct
import sys
from pathlib import Path


def verify(path, target):
    with Path(path).open("rb") as f:
        header = f.read(64)
        if target.endswith("-android") or target == "x86_64-unknown-linux-gnu":
            machine = {"aarch64-linux-android": 183, "x86_64-linux-android": 62, "x86_64-unknown-linux-gnu": 62}[target]
            assert len(header) == 64 and header[:6] == b"\x7fELF\x02\x01", "Expected a 64-bit little-endian ELF"
            assert struct.unpack_from("<HH", header, 16) == (3, machine), "Incorrect ELF type or architecture"
        elif target == "x86_64-pc-windows-msvc":
            assert len(header) == 64 and header[:2] == b"MZ", "Expected PE DLL"
            f.seek(struct.unpack_from("<I", header, 60)[0])
            pe = f.read(24)
            assert len(pe) == 24 and pe[:4] == b"PE\0\0", "Invalid PE header"
            assert struct.unpack_from("<H", pe, 4)[0] == 0x8664, "Incorrect PE architecture"
            assert struct.unpack_from("<H", pe, 22)[0] & 0x2000, "Expected DLL"
        else:
            raise ValueError(target)
    assert Path(path).stat().st_size > 4096, "Truncated native library"


if __name__ == "__main__":
    verify(*sys.argv[1:])
