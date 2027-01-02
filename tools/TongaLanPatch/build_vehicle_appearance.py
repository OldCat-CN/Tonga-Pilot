"""Extend the verified roster and local profile callbacks for BFV vehicle cosmetics."""
import argparse
import hashlib
import struct
import tempfile
from pathlib import Path

from build_factions_runtime import symbol
from build_lan_runtime import Coff, PE, align, compile_payload

BASE_SIZE = 9_447_424
BASE_SHA256 = "00B7F4265C44D408D87D5620BB1B0DFA7B4B4608E66E92E824483B10167E7EB8"
EXTERNALS = {
    "other_screen": 0x88F2AB,
    "current_request": 0x88F142,
    "save_field": 0x88F3F5,
    "inventory": 0x88FF38,
    "by_id": 0x890041,
    "slot_of": 0x8900F1,
    "text_equal": 0x8905F2,
    "fingerprint": 0x890808,
    "unique": 0x89082B,
    "__imp_GetEnvironmentVariableW": 0x5472A8,
    "__imp_malloc": 0x547AE8,
    "__imp_free": 0x547AF0,
    "__imp__errno": 0x547C68,
    "__imp_fclose": 0x547CC0,
    "__imp_fwrite": 0x547CD0,
    "__imp_ferror": 0x547CF8,
    "__imp_fread": 0x547D20,
    "__imp__wfopen": 0x547D48,
}

# The V9 classifier has already checked entity, widget and input/output types.
# Only redirect its unmatched type branch, not the two weapon comparisons.
# The two calls run with the original profile lock held.
SITES = (
    (0x88F10C, b"\x0f\x85", "other_screen", "vehicle_screen"),
    (0x88F3D6, b"\xe8", "save_field", "save_vehicle_field"),
    (0x88FA76, b"\xe8", "inventory", "restore_vehicle_fields"),
)


def build(base: Path, output: Path, compiler: str):
    original = base.read_bytes()
    if len(original) != BASE_SIZE or hashlib.sha256(original).hexdigest().upper() != BASE_SHA256:
        raise ValueError("Expected the verified factions runtime")
    if output.resolve() == base.resolve():
        raise ValueError("Keep the verified base separate")
    data = bytearray(original)
    pe = PE(data)
    code = pe.sections[-1]
    if code["name"] != ".tglan" or code["ptr"] + code["size"] != len(data):
        raise ValueError("Unexpected code section")
    state = pe.find_section(".tgstate")
    state_index = pe.sections.index(state)
    state_start = align(max(state["vsize"], state["size"]), 16)

    with tempfile.TemporaryDirectory(prefix="tonga-vehicle-") as tmp:
        obj = Path(tmp) / "vehicle.o"
        compile_payload(Path(__file__).with_name("vehicle_appearance.c"), compiler, obj,
                        extra_flags=("-fno-strict-aliasing", "-mcmodel=small", "-Wall", "-Werror"))
        coff = Coff(obj)

    layout = {}
    cursor = code["vsize"]
    state_size = 0
    for i, row in coff.sections.items():
        if row["name"] == ".tpstate":
            if state_size or any(row["data"]) or row["relocations"]:
                raise ValueError("Expected a single zero-initialized counter block")
            state_size = len(row["data"])
            layout[i] = state["va"] + state_start
        elif row["name"] == ".text" or row["name"].startswith(".rdata"):
            if any(kind != 4 for _, _, kind in row["relocations"]):
                raise ValueError("Only RIP-relative references are supported")
            cursor = align(cursor, 16)
            layout[i] = code["va"] + cursor
            cursor += len(row["data"])
        elif row["data"] and row["name"] not in (".llvm_addrsig", ".drectve"):
            raise ValueError(f"Unexpected non-empty section {row['name']}")
    if not state_size or state["va"] + state_start + state_size > pe.sections[state_index + 1]["va"]:
        raise ValueError("No space for counters")

    raw_size = align(cursor, 512)
    data.extend(bytes(raw_size - code["size"]))
    for i, blob in coff.link(layout, EXTERNALS).items():
        if coff.sections[i]["name"] != ".tpstate":
            pos = code["ptr"] + layout[i] - code["va"]
            data[pos:pos + len(blob)] = blob

    allowed = set(range(code["ptr"] + code["vsize"], len(data)))
    targets = {}
    for site, opcode, old, name in SITES:
        ip = site + len(opcode) + 4
        at = pe.rva_to_offset(site)
        if data[at:at + len(opcode)] != opcode or ip + struct.unpack_from(
                "<i", data, at + len(opcode))[0] != EXTERNALS[old]:
            raise ValueError(f"Unexpected prior instruction at {site:#x}")
        section, offset = symbol(coff, name)
        targets[name] = layout[section] + offset
        struct.pack_into("<i", data, at + len(opcode), targets[name] - ip)
        allowed.update(range(at + len(opcode), at + len(opcode) + 4))

    header = pe.section_table + (pe.sections_count - 1) * 40
    for pos, value in (
        (header + 8, cursor), (header + 16, raw_size),
        (pe.section_table + state_index * 40 + 8, state_start + state_size),
        (pe.opt + 4, struct.unpack_from("<I", data, pe.opt + 4)[0] + raw_size - code["size"]),
        (pe.opt + 56, align(code["va"] + cursor, 4096)),
    ):
        struct.pack_into("<I", data, pos, value)
        allowed.update(range(pos, pos + 4))

    final = PE(data)
    if final.sections[-1]["vsize"] != cursor or final.sections[-1]["size"] != raw_size:
        raise ValueError("Final code layout mismatch")
    for site, opcode, _, name in SITES:
        at = final.rva_to_offset(site) + len(opcode)
        if site + len(opcode) + 4 + struct.unpack_from("<i", data, at)[0] != targets[name]:
            raise ValueError(f"Invalid vehicle callback {name}")
    if any(a != b and i not in allowed for i, (a, b) in enumerate(zip(original, data))):
        raise ValueError("Unexpected change outside the vehicle stage")
    output.write_bytes(data)
    print(f"{len(data)} bytes, SHA-256 {hashlib.sha256(data).hexdigest().upper()}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--base", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--compiler", required=True)
    args = parser.parse_args()
    build(args.base, args.output, args.compiler)
