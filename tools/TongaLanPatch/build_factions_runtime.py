"""Append live team-faction reporting to the verified TONGA runtime."""
import argparse
import hashlib
import struct
import tempfile
from pathlib import Path

from build_lan_runtime import Coff, PE, align, compile_payload

BASE_SIZE = 9_444_864
BASE_SHA256 = "DFCFE2645954A77993DDE799CD493A9082A07672567088DD0ED739A5D4A15BED"

# (call RVA, original target RVA, payload symbol)
CALL_PATCHES = (
    (0x262DC2, 0x2ED9B0, "fac_script_manager_ready_hook"),
    (0x168FA, 0x0FBE50, "fac_clientstate_hook"),
)

EXTERNALS = {
    "fac_original_script_manager_load": 0x2ED9B0,
    "fac_original_json_copy": 0x0FBE50,
    "fac_json_at": 0x00A660,
    "fac_lua_gettop": 0x372460,
    "fac_lua_settop": 0x372470,
    "fac_lua_pcall": 0x375330,
    "fac_lua_newthread": 0x372310,
    "fac_lua_sandboxthread": 0x376820,
    "fac_lua_script_context": 0x2B4170,
    "fac_lua_pushcclosurek": 0x373DE0,
    "fac_luau_load": 0x3773D0,
    "fac_lua_tolstring": 0x373050,
    "fac_lua_tointegerx": 0x372DC0,
    "fac_luau_compile": 0x3A31E0,
    "fac_lua_compile_free_slot": 0x547AF0,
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
        raise ValueError("Expected the verified roster runtime base")
    if base.resolve() == output.resolve():
        raise ValueError("Keep the verified input separate")

    data = bytearray(original)
    pe = PE(data)
    code = pe.sections[-1]
    if code["name"] != ".tglan" or code["ptr"] + code["size"] != len(data):
        raise ValueError("Unexpected final code section")
    state = pe.find_section(".tgstate")
    state_index = pe.sections.index(state)
    next_va = pe.sections[state_index + 1]["va"]
    state_start = state["va"] + align(max(state["size"], state["vsize"]), 16)

    with tempfile.TemporaryDirectory(prefix="tonga-factions-") as tmp:
        obj = Path(tmp) / "factions_runtime.o"
        compile_payload(
            Path(__file__).with_name("factions_runtime.c"),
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
                raise ValueError("Faction cache state must be zero-initialized")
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
        raise ValueError("Faction cache state does not fit in the .tgstate tail")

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

    for site, original_target, symbol_name in CALL_PATCHES:
        at = pe.rva_to_offset(site)
        if data[at] != 0xE8 or site + 5 + struct.unpack_from("<i", data, at + 1)[0] != original_target:
            raise ValueError(f"Unexpected call instruction at RVA {site:#x}")
        section, entry = symbol(coff, symbol_name)
        target = layout[section] + entry
        struct.pack_into("<i", data, at + 1, target - (site + 5))
        allowed.update(range(at, at + 5))

    code_index = pe.sections_count - 1
    state_header = pe.section_table + state_index * 40
    code_header = pe.section_table + code_index * 40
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
    result = {
        "size": len(data),
        "sha256": digest,
        "state_rva": state_start,
        "state_size": state_size,
    }
    print(f"{len(data)} bytes, SHA-256 {digest}")
    return result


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
