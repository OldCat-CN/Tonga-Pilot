"""Append roster team synchronization hooks to the verified runtime."""
import argparse
import hashlib
import struct
import tempfile
from pathlib import Path

from build_lan_runtime import Coff, PE, align, compile_payload

BASE_SIZE = 9_444_352
BASE_SHA256 = "829184EA035F9F5C5160D59ED409E3D88C9DBDF840A200019D44167EDA0B6CE5"

PLAYERSTATS_TARGET = 0x264180
STATS_RECEIVE_SITES = (0x269D4E, 0x26AA78)
SWITCHTEAM_AFTER_SEND = 0x267795
SWITCHTEAM_AFTER_SEND_ORIGINAL = bytes.fromhex("48 8d 4d a8 ba 01 00 00 00")

EXTERNALS = {
    "original_playerstats": 0x264180,
    "roster_switchteam_send": 0x2675A0,
    "roster_after_send_continue": 0x26779E,
    "roster_wrapper_epilogue": 0x267C53,
}


def symbol(coff: Coff, name: str) -> tuple[int, int]:
    for symbol_name, value, section in coff.symbols.values():
        if symbol_name == name:
            if section <= 0:
                raise ValueError(f"Symbol {name!r} is not defined in a section")
            return section, value
    raise ValueError(f"Missing payload symbol {name!r}")


def build(base: Path, output: Path, compiler: str) -> dict:
    original = base.read_bytes()
    if len(original) != BASE_SIZE or hashlib.sha256(original).hexdigest().upper() != BASE_SHA256:
        raise ValueError("Expected the verified 1.4.0 roster runtime base")
    if base.resolve() == output.resolve():
        raise ValueError("Keep the verified input separate")

    data = bytearray(original)
    pe = PE(data)
    code = pe.sections[-1]
    if code["name"] != ".tglan" or code["ptr"] + code["size"] != len(data):
        raise ValueError("Unexpected final code section")
    state = pe.find_section(".tgstate")
    next_va = pe.sections[pe.sections.index(state) + 1]["va"]
    state_start = state["va"] + align(max(state["size"], state["vsize"]), 16)

    with tempfile.TemporaryDirectory(prefix="tonga-roster-") as tmp:
        obj = Path(tmp) / "roster_runtime.o"
        compile_payload(
            Path(__file__).with_name("roster_runtime.c"),
            compiler,
            obj,
            extra_flags=("-fno-strict-aliasing", "-mcmodel=small", "-Wall", "-Werror"),
        )
        coff = Coff(obj)

    layout: dict[int, int] = {}
    cursor = align(code["vsize"], 16)
    state_size = 0
    for index, row in coff.sections.items():
        if row["name"] == ".tpstate":
            if any(row["data"]) or row["relocations"]:
                raise ValueError("Roster replay state must be zero-initialized")
            state_size = len(row["data"])
            layout[index] = state_start
        elif row["name"] == ".text" or row["name"].startswith(".rdata"):
            if any(kind != 4 for _, _, kind in row["relocations"]):
                raise ValueError("Only RIP-relative references are permitted")
            cursor = align(cursor, 16)
            layout[index] = code["va"] + cursor
            cursor += len(row["data"])
        elif row["data"] and row["name"] not in (".drectve", ".llvm_addrsig"):
            raise ValueError(f"Unplaced non-empty COFF section {row['name']!r}")

    if state_size == 0 or state_start + state_size > next_va:
        raise ValueError("Roster replay state does not fit in the .tgstate tail")

    linked = coff.link(layout, EXTERNALS)
    new_vsize = cursor
    new_raw_size = align(new_vsize, 0x200)
    data.extend(b"\0" * (code["ptr"] + new_raw_size - len(data)))
    for index, blob in linked.items():
        if coff.sections[index]["name"] == ".tpstate":
            continue
        start = code["ptr"] + layout[index] - code["va"]
        data[start:start + len(blob)] = blob

    allowed = set(range(code["ptr"] + code["vsize"], code["ptr"] + new_raw_size))
    for index, blob in linked.items():
        name = coff.sections[index]["name"]
        if name == ".tpstate":
            continue
        start = code["ptr"] + layout[index] - code["va"]
        if start < code["ptr"] + code["vsize"]:
            allowed.update(range(start, start + len(blob)))

    for site in STATS_RECEIVE_SITES:
        at = pe.rva_to_offset(site)
        if data[at] != 0xE8 or site + 5 + struct.unpack_from("<i", data, at + 1)[0] != PLAYERSTATS_TARGET:
            raise ValueError(f"Unexpected playerstats caller at RVA {site:#x}")
        section, entry = symbol(coff, "roster_stats_via_rsi")
        target = layout[section] + entry
        struct.pack_into("<i", data, at + 1, target - (site + 5))
        allowed.update(range(at, at + 5))

    at = pe.rva_to_offset(SWITCHTEAM_AFTER_SEND)
    if data[at:at + len(SWITCHTEAM_AFTER_SEND_ORIGINAL)] != SWITCHTEAM_AFTER_SEND_ORIGINAL:
        raise ValueError("Unexpected switchteam post-send instruction sequence")
    section, entry = symbol(coff, "roster_after_team_send")
    target = layout[section] + entry
    data[at:at + 9] = b"\xE9" + struct.pack("<i", target - (SWITCHTEAM_AFTER_SEND + 5)) + b"\x90" * 4
    allowed.update(range(at, at + 9))

    code_index = pe.sections_count - 1
    state_index = pe.sections.index(state)
    code_header = pe.section_table + code_index * 40
    state_header = pe.section_table + state_index * 40
    state_new_vsize = state_start - state["va"] + state_size
    code_size, = struct.unpack_from("<I", data, pe.opt + 4)
    for at, value in (
        (code_header + 8, new_vsize),
        (code_header + 16, new_raw_size),
        (state_header + 8, state_new_vsize),
        (pe.opt + 4, code_size + new_raw_size - code["size"]),
        (pe.opt + 56, align(code["va"] + new_vsize, 4096)),
    ):
        struct.pack_into("<I", data, at, value)
        allowed.update(range(at, at + 4))

    for index in range(len(original)):
        if data[index] != original[index] and index not in allowed:
            raise ValueError(f"Unexpected changed byte at file offset {index:#x}")

    output.write_bytes(data)
    digest = hashlib.sha256(data).hexdigest().upper()
    print(f"{len(data)} bytes, SHA-256 {digest}")
    return {"size": len(data), "sha256": digest}


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--base", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--compiler", required=True)
    args = parser.parse_args()
    build(args.base, args.output, args.compiler)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
