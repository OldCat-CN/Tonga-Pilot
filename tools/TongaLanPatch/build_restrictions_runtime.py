"""Append deployment restrictions to the verified V9/LAN/reset/GameSettings runtime."""
import argparse
import hashlib
import struct
import tempfile
from pathlib import Path

from build_lan_runtime import Coff, PE, align, compile_payload

BASE_SIZE = 9_434_624
BASE_SHA256 = "33546B7757ADCD273DC8D4497040F1574D63FA46F3482CB1A03F40ECAE8487E8"
REGISTRATION_CALL = 0x2941C0
REGISTER = 0x2A8E10
IMPORTS = {
    "__imp_GetEnvironmentVariableW": 0x5472A8,
    "__imp__wfopen": 0x547D48,
    "__imp_fclose": 0x547CC0,
}


def build(base: Path, output: Path, compiler: str):
    data = bytearray(base.read_bytes())
    if len(data) != BASE_SIZE or hashlib.sha256(data).hexdigest().upper() != BASE_SHA256:
        raise ValueError("Expected the verified V9/LAN/reset/official-GameSettings runtime")
    if base.resolve() == output.resolve():
        raise ValueError("Keep the verified input separate from the output")
    pe = PE(data)
    section = pe.sections[-1]
    if section["name"] != ".tglan" or section["va"] != 0x90E000 or section["ptr"] + section["size"] != len(data):
        raise ValueError("Unexpected runtime section layout")
    state = pe.find_section(".tgstate")
    state_index = pe.sections.index(state)
    next_va = pe.sections[state_index + 1]["va"]
    state_offset = align(max(state["size"], state["vsize"]), 16)
    at = pe.rva_to_offset(REGISTRATION_CALL)
    if data[at] != 0xE8 or REGISTRATION_CALL + 5 + struct.unpack_from("<i", data, at + 1)[0] != REGISTER:
        raise ValueError("Unexpected equipment registration call")
    with tempfile.TemporaryDirectory(prefix="tonga-restrictions-") as tmp:
        obj = Path(tmp) / "restrictions.o"
        compile_payload(Path(__file__).with_name("restrictions_runtime.c"), compiler, obj,
                        extra_flags=("-fno-strict-aliasing", "-mcmodel=small"))
        coff = Coff(obj)
    offset = align(section["vsize"], 16)
    layouts = {}
    state_size = 0
    size = offset
    for index, row in coff.sections.items():
        if row["name"] == ".tpstate":
            if row["relocations"] or any(row["data"]):
                raise ValueError("Restriction state must be zero-initialized")
            state_size = len(row["data"])
            if state_size == 0 or state_offset + state_size > next_va:
                raise ValueError("Restriction state does not fit in the .tgstate tail")
            layouts[index] = state["va"] + state_offset
            continue
        if row["name"] == ".text" or row["name"].startswith(".rdata"):
            size = align(size, 16)
            layouts[index] = section["va"] + size
            size += len(row["data"])
    for index in layouts:
        if any(kind != 4 for _, _, kind in coff.sections[index]["relocations"]):
            raise ValueError("Payload must use only RIP-relative relocations")
    linked = coff.link(layouts, {"register_hook": REGISTER, "resolve_original": 0x2A8F80,
                                "root": 0x7E9670, **IMPORTS})
    raw_size = align(size, 0x200)
    data.extend(b"\0" * (section["ptr"] + raw_size - len(data)))
    for index, content in linked.items():
        if coff.sections[index]["name"] == ".tpstate":
            continue
        start = section["ptr"] + layouts[index] - section["va"]
        data[start:start + len(content)] = content
    _, entry, index = next(s for s in coff.symbols.values() if s[0] == "register_restriction_hooks")
    hook = layouts[index] + entry
    struct.pack_into("<i", data, at + 1, hook - REGISTRATION_CALL - 5)
    header = pe.section_table + (pe.sections_count - 1) * 40
    struct.pack_into("<I", data, header + 8, size)
    struct.pack_into("<I", data, header + 16, raw_size)
    old_code_size, = struct.unpack_from("<I", data, pe.opt + 4)
    struct.pack_into("<I", data, pe.opt + 4, old_code_size + size - section["vsize"])
    struct.pack_into("<I", data, pe.opt + 56, align(section["va"] + size, 0x1000))
    state_header = pe.section_table + state_index * 40
    struct.pack_into("<I", data, state_header + 8, state_offset + state_size)
    final = PE(data)
    if final.sections[-1]["size"] != raw_size or final.sections[-1]["vsize"] != size:
        raise ValueError("Final section layout mismatch")
    # All earlier bytes are retained except the one call and PE size fields.
    changed = {i for i, (a, b) in enumerate(zip(base.read_bytes(), data)) if a != b}
    allowed = set(range(at + 1, at + 5))
    for location in (header + 8, header + 16, pe.opt + 4, pe.opt + 56):
        allowed.update(range(location, location + 4))
    allowed.update(range(state_header + 8, state_header + 12))
    allowed.update(range(section["ptr"] + offset, len(data)))
    if changed - allowed:
        raise ValueError("Unexpected changes outside the appended restriction stage")
    output.write_bytes(data)
    print(f"{len(data)} bytes, SHA-256 {hashlib.sha256(data).hexdigest().upper()}")
    return hook


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--base", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--compiler", required=True)
    args = parser.parse_args()
    build(args.base, args.output, args.compiler)
