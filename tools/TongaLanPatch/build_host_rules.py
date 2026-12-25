"""Append host initialization and strict readback to the verified rule-lock stage."""
import argparse
import hashlib
import struct
import tempfile
from pathlib import Path

from build_lan_runtime import Coff, PE, align, compile_payload

BASE_SIZE = 9_437_696
BASE_SHA256 = "70E0AC22716FF349AEFC13EB879F12F14563DAD1C5593460FDC2CD7776D95274"
CALLS = {
    0x1B442: (0xFBE50, "capture_room"),
    0x1B487: (0x12AE0, "capture_room"),
    0x1B4E4: (0x12AE0, "capture_update"),
    0x277382: (0x90F2F0, "read_host_rules"),
    0x2941C0: (0x910640, "register_host_rules"),
}


def build(base: Path, output: Path, compiler: str):
    original = base.read_bytes()
    if len(original) != BASE_SIZE or hashlib.sha256(original).hexdigest().upper() != BASE_SHA256:
        raise ValueError("Expected the verified 1.3.17 rule-lock runtime")
    if base.resolve() == output.resolve():
        raise ValueError("Keep the verified input separate")
    data = bytearray(original)
    pe = PE(data)
    code = pe.sections[-1]
    state = pe.find_section(".tgstate")
    if code["name"] != ".tglan" or code["ptr"] + code["size"] != len(data):
        raise ValueError("Unexpected final section")
    # Reserve zero-initialized bytes after the writable state, with no new
    # file-backed state and no changes to executable section permissions.
    state_index = pe.sections.index(state)
    pending = align(max(state["size"], state["vsize"]), 16)
    if state["va"] + pending + 128 > pe.sections[state_index + 1]["va"]:
        raise ValueError("No space for the host snapshot")
    with tempfile.TemporaryDirectory(prefix="tonga-host-rules-") as tmp:
        obj = Path(tmp) / "host_rules.o"
        compile_payload(Path(__file__).with_name("host_rules.c"), compiler, obj,
                        extra_flags=("-fno-strict-aliasing", "-mcmodel=small", "-Wall", "-Werror"))
        coff = Coff(obj)
    layout = {}
    size = code["vsize"]
    for index, row in coff.sections.items():
        if row["name"] == ".tpstate":
            if len(row["data"]) > 128 or any(row["data"]) or row["relocations"]:
                raise ValueError("Snapshot must use zero-initialized state")
            layout[index] = state["va"] + pending
            continue
        if row["name"] == ".text" or row["name"].startswith(".rdata"):
            if any(kind != 4 for _, _, kind in row["relocations"]):
                raise ValueError("Only RIP-relative references are permitted")
            size = align(size, 16)
            layout[index] = code["va"] + size
            size += len(row["data"])
    linked = coff.link(layout, {"previous_registration": CALLS[0x2941C0][0],
                                "register_hook": 0x2A8E10, "resolve_original": 0x2A8F80,
                                "json_copy": 0x12AE0, "json_at": 0xA660})
    raw = align(size, 0x200)
    data.extend(bytes(code["ptr"] + raw - len(data)))
    for index, blob in linked.items():
        if coff.sections[index]["name"] == ".tpstate":
            continue
        start = code["ptr"] + layout[index] - code["va"]
        data[start:start + len(blob)] = blob
    allowed = set(range(code["ptr"] + code["vsize"], len(original)))
    for address, (before, name) in CALLS.items():
        at = pe.rva_to_offset(address)
        if data[at] != 0xE8 or address + 5 + struct.unpack_from("<i", data, at + 1)[0] != before:
            raise ValueError(f"Unexpected {name} call")
        _, entry, index = next(s for s in coff.symbols.values() if s[0] == name)
        struct.pack_into("<i", data, at + 1, layout[index] + entry - address - 5)
        allowed.update(range(at + 1, at + 5))
    header = pe.section_table + (pe.sections_count - 1) * 40
    code_size, = struct.unpack_from("<I", data, pe.opt + 4)
    for at, value in ((pe.section_table + state_index * 40 + 8, pending + 128),
                      (header + 8, size), (header + 16, raw),
                      (pe.opt + 4, code_size + raw - code["size"]),
                      (pe.opt + 56, align(code["va"] + size, 4096))):
        struct.pack_into("<I", data, at, value)
        allowed.update(range(at, at + 4))
    if any(a != b and i not in allowed for i, (a, b) in enumerate(zip(original, data))):
        raise ValueError("Unexpected changes to previous stages")
    output.write_bytes(data)
    print(f"{len(data)} bytes, SHA-256 {hashlib.sha256(data).hexdigest().upper()}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--base", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--compiler", required=True)
    args = parser.parse_args()
    build(args.base, args.output, args.compiler)
