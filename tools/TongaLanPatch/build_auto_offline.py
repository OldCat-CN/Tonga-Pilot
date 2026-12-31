"""Append the launcher-requested auto-offline trigger to the verified stage 9 runtime."""
import argparse
import hashlib
import struct
import tempfile
from pathlib import Path

from build_factions_runtime import symbol
from build_lan_runtime import Coff, PE, align, compile_payload

BASE_SIZE = 9_451_520
BASE_SHA256 = "F998B712674812B512BB47E4FB0163CE37C8EA579ED7325BF059AC74BD6DFD92"
SITE = 0xFC2A4
ORIGINAL_TARGET = 0x1AD80
MARKER = b"TongaPilot-AutoOffline-v1"
EXTERNALS = {
    "original_command": ORIGINAL_TARGET,
    "go_offline": 0x257800,
}


def build(base: Path, output: Path, compiler: str):
    original = base.read_bytes()
    if len(original) != BASE_SIZE or hashlib.sha256(original).hexdigest().upper() != BASE_SHA256:
        raise ValueError("Expected the verified 1.6.0 loadout-storage runtime")
    if base.resolve() == output.resolve():
        raise ValueError("Keep the verified input separate from the output")

    data = bytearray(original)
    pe = PE(data)
    code = pe.sections[-1]
    if code["name"] != ".tglan" or code["ptr"] + code["size"] != len(data):
        raise ValueError("Unexpected final code section")

    with tempfile.TemporaryDirectory(prefix="tonga-auto-offline-") as tmp:
        obj = Path(tmp) / "auto_offline.o"
        compile_payload(
            Path(__file__).with_name("auto_offline.c"),
            compiler,
            obj,
            extra_flags=("-fno-strict-aliasing", "-mcmodel=small", "-Wall", "-Werror"),
        )
        coff = Coff(obj)

    layout = {}
    cursor = align(code["vsize"], 16)
    for index, row in coff.sections.items():
        if row["name"] == ".text" or row["name"].startswith(".rdata") or row["name"].startswith(".rodata"):
            if any(kind != 4 for _, _, kind in row["relocations"]):
                raise ValueError("Only RIP-relative references are supported")
            cursor = align(cursor, 16)
            layout[index] = code["va"] + cursor
            cursor += len(row["data"])
        elif row["data"] and row["name"] not in (".drectve", ".llvm_addrsig"):
            raise ValueError(f"Unplaced non-empty COFF section {row['name']!r}")

    linked = coff.link(layout, EXTERNALS)
    raw_size = align(cursor, 0x200)
    data.extend(bytes(code["ptr"] + raw_size - len(data)))
    for index, blob in linked.items():
        start = code["ptr"] + layout[index] - code["va"]
        data[start:start + len(blob)] = blob

    site_offset = pe.rva_to_offset(SITE)
    if data[site_offset] != 0xE8 or SITE + 5 + struct.unpack_from("<i", data, site_offset + 1)[0] != ORIGINAL_TARGET:
        raise ValueError("Unexpected RCON command handler call")
    section, entry = symbol(coff, "command_with_auto_offline")
    target = layout[section] + entry
    struct.pack_into("<i", data, site_offset + 1, target - (SITE + 5))

    allowed = set(range(site_offset + 1, site_offset + 5)) | set(range(code["ptr"] + code["vsize"], len(data)))
    header = pe.section_table + (pe.sections_count - 1) * 40
    code_size = struct.unpack_from("<I", data, pe.opt + 4)[0]
    for at, value in (
        (header + 8, cursor),
        (header + 16, raw_size),
        (pe.opt + 4, code_size + raw_size - code["size"]),
        (pe.opt + 56, align(code["va"] + cursor, 4096)),
    ):
        struct.pack_into("<I", data, at, value)
        allowed.update(range(at, at + 4))

    final = PE(data)
    if (
        final.sections[-1]["vsize"] != cursor
        or final.sections[-1]["size"] != raw_size
        or SITE + 5 + struct.unpack_from("<i", data, site_offset + 1)[0] != target
        or MARKER not in data
        or any(a != b and i not in allowed for i, (a, b) in enumerate(zip(original, data)))
    ):
        raise ValueError("Unexpected change outside the RCON auto-offline hook")

    output.write_bytes(data)
    print(f"{len(data)} bytes, SHA-256 {hashlib.sha256(data).hexdigest().upper()}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--base", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--compiler", required=True)
    args = parser.parse_args()
    build(args.base, args.output, args.compiler)
