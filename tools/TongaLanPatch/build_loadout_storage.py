"""Move the V6 loadout path on the verified vehicle appearance runtime."""
import argparse
import hashlib
import struct
import tempfile
from pathlib import Path

from build_factions_runtime import symbol
from build_lan_runtime import Coff, PE, align, compile_payload
from build_vehicle_appearance import EXTERNALS as VEHICLE_IMPORTS

BASE_SIZE = 9_449_984
BASE_SHA256 = "0D9714E6859C47C3626999B1F91B75903DC99C5DEBE08B5033BB90D2F3CC16B3"
SITE = 0x89015B
EXTERNALS = {
    **{k: v for k, v in VEHICLE_IMPORTS.items() if k.startswith("__imp_")},
    "__imp_MoveFileExW": 0x547420,
    "loadout_state": 0x8D2098,
    "read_v6_bank": 0x890615,
    "read_loadout": 0x890217,
    "path_error": 0x89025C,
}


def build(base: Path, output: Path, compiler: str):
    original = base.read_bytes()
    if len(original) != BASE_SIZE or hashlib.sha256(original).hexdigest().upper() != BASE_SHA256:
        raise ValueError("Expected the verified vehicle appearance runtime")
    if output.resolve() == base.resolve():
        raise ValueError("Keep the verified base separate")
    data = bytearray(original)
    pe = PE(data)
    code = pe.sections[-1]
    if code["name"] != ".tglan" or code["ptr"] + code["size"] != len(data):
        raise ValueError("Unexpected final code section")
    for rva, expected in (
        (SITE, "488d0dde0d0000"), (0x89018A, "488d1d071f0400"),
        (EXTERNALS["read_loadout"], "488d158e22040031ff31c9"),
        (EXTERNALS["path_error"], "ff05121e040031ff"),
        (EXTERNALS["loadout_state"], "010000000000000000000000"),
    ):
        if not data.startswith(bytes.fromhex(expected), pe.rva_to_offset(rva)):
            raise ValueError(f"Unexpected V6 layout at {rva:#x}")

    with tempfile.TemporaryDirectory(prefix="tonga-loadout-") as tmp:
        obj = Path(tmp) / "storage.o"
        compile_payload(Path(__file__).with_name("loadout_storage.c"), compiler, obj,
                        extra_flags=("-mcmodel=small", "-Wall", "-Werror"))
        coff = Coff(obj)

    layout = {}
    cursor = code["vsize"]
    for i, row in coff.sections.items():
        if row["name"] == ".text" or row["name"].startswith(".rdata"):
            if any(kind != 4 for _, _, kind in row["relocations"]):
                raise ValueError("Only RIP-relative references are supported")
            cursor = align(cursor, 16)
            layout[i] = code["va"] + cursor
            cursor += len(row["data"])
    raw_size = align(cursor, 512)
    data.extend(bytes(raw_size - code["size"]))
    for i, blob in coff.link(layout, EXTERNALS).items():
        pos = code["ptr"] + layout[i] - code["va"]
        data[pos:pos + len(blob)] = blob

    index, offset = symbol(coff, "loadout_path")
    target = layout[index] + offset
    at = pe.rva_to_offset(SITE)
    data[at:at+7] = b"\xe9" + struct.pack("<i", target - SITE - 5) + b"\x90\x90"
    allowed = set(range(at, at+7)) | set(range(code["ptr"] + code["vsize"], len(data)))
    header = pe.section_table + (pe.sections_count - 1) * 40
    for pos, value in (
        (header + 8, cursor), (header + 16, raw_size),
        (pe.opt + 4, struct.unpack_from("<I", data, pe.opt + 4)[0] + raw_size - code["size"]),
        (pe.opt + 56, align(code["va"] + cursor, 4096)),
    ):
        struct.pack_into("<I", data, pos, value)
        allowed.update(range(pos, pos+4))
    final = PE(data)
    if (final.sections[-1]["vsize"] != cursor or final.sections[-1]["size"] != raw_size or
            SITE + 5 + struct.unpack_from("<i", data, at + 1)[0] != target or
            any(a != b and i not in allowed for i, (a, b) in enumerate(zip(original, data)))):
        raise ValueError("Unexpected change outside V6 path initialization")
    output.write_bytes(data)
    print(f"{len(data)} bytes, SHA-256 {hashlib.sha256(data).hexdigest().upper()}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--base", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--compiler", required=True)
    args = parser.parse_args()
    build(args.base, args.output, args.compiler)
