"""Build the confirmed specialization reset fix on the verified 0.25.1 runtime."""
import argparse
import hashlib
import struct
import tempfile
from pathlib import Path

from build_lan_runtime import Coff, PE, align, compile_payload

LAN_SHA256 = "F9DE6F29EF810AC6B08CED019985982086B2CDBD2EF2AF4D8C3854857975ABB1"
CONTEXT = 0x7EB1C8
REGISTRATION = 0x29424E
ACTION = 0x295480
PROVIDER_RESET = 0x140AC1920
RESOLVE = 0x295497
CLEAR = 0x29552E
DONE = 0x2955E2


def build(base: Path, output: Path, gcc: str):
    data = bytearray(base.read_bytes())
    if len(data) != 9_427_968 or hashlib.sha256(data).hexdigest().upper() != LAN_SHA256:
        raise ValueError("Expected the verified Tonga-Admin-V9 + LAN build from 0.25.1")
    if base.resolve() == output.resolve():
        raise ValueError("Keep the input for reproducible builds")

    pe = PE(data)
    section = pe.sections[-1]
    if section["name"] != ".tglan" or section["va"] != 0x90E000 or section["ptr"] + section["size"] != len(data):
        raise ValueError("Unexpected LAN section layout")

    with tempfile.TemporaryDirectory(prefix="tonga-reset-") as tmp:
        obj = Path(tmp) / "reset.o"
        compile_payload(Path(__file__).with_name("talent_reset.c"), gcc, obj,
                        extra_flags=("-fno-strict-aliasing", "-mcmodel=small"))
        coff = Coff(obj)
    symbol, = (s for s in coff.symbols.values() if s[0] == "resolve_talent_reset")
    _, entry, index = symbol
    text = coff.sections[index]
    if any(kind != 4 for _, _, kind in text["relocations"]):
        raise ValueError("Expected only image-relative calls and references")
    if text["name"] != ".text" or not 0 <= entry < len(text["data"]):
        raise ValueError("Expected the reset resolver in .text")

    # Retain the complete LAN payload, both worker targets and SizeOfImage.
    offset = align(section["vsize"], 16)
    code_rva = section["va"] + offset
    payload = coff.link({index: code_rva}, {
        "resolve_original": 0x2A8F80,
        "reset_action": ACTION,
    })[index]
    size = offset + len(payload)
    if size > 0x1000:
        raise ValueError("Resolver exceeds the final mapped page")
    raw_size = align(size, 0x200)
    data[section["ptr"] + offset:] = payload.ljust(raw_size - offset, b"\0")
    header = pe.section_table + (pe.sections_count - 1) * 40
    struct.pack_into("<I", data, header + 8, size)
    struct.pack_into("<I", data, header + 16, raw_size)
    old_code_size, = struct.unpack_from("<I", data, pe.opt + 4)
    struct.pack_into("<I", data, pe.opt + 4, old_code_size + size - section["vsize"])

    # Replace the dialog-close and frame-poll registrations with the single
    # BFV specialization reset action. Keep the existing V9 callback frame.
    # RSI is the registration base loaded by V9 at the start of this block.
    reg = pe.rva_to_offset(REGISTRATION)
    data[reg:pe.rva_to_offset(0x294261)] = b"\x90" * (0x294261 - REGISTRATION)
    struct.pack_into("<i", data, pe.rva_to_offset(0x294264), PROVIDER_RESET - 0x1409A1F50)

    # The untouched Win64 prologue saves RSI, RBP and XMM6. The first three
    # arguments are already in RCX/RDX/R8. Pass the context and UI return
    # address as arguments 4/5, then rejoin the V9 refresh and save path.
    target = code_rva + entry
    code = bytearray()

    def relative(op, rva):
        code.extend(op)
        code.extend(struct.pack("<i", rva - (RESOLVE + len(code) + 4)))

    code.extend(b"\x48\x8b\x45\x18")     # mov rax, [rbp+0x18]
    code.extend(b"\x48\x89\x44\x24\x20") # mov [rsp+0x20], rax
    relative(b"\x4c\x8d\x0d", CONTEXT)   # lea r9, [context]
    relative(b"\xe8", target)           # call resolve_talent_reset
    code.extend(b"\x48\x85\xc0")         # test rax, rax
    relative(b"\x0f\x84", DONE)         # skip if identity cannot be confirmed
    relative(b"\x48\x8b\x15", CONTEXT)   # mov rdx, [context.tree]
    relative(b"\xe9", CLEAR)
    if len(code) > CLEAR - RESOLVE:
        raise ValueError("Reset dispatch too large")
    data[pe.rva_to_offset(RESOLVE):pe.rva_to_offset(CLEAR)] = code.ljust(CLEAR - RESOLVE, b"\x90")
    output.write_bytes(data)
    print(f"{len(data)} bytes, SHA-256 {hashlib.sha256(data).hexdigest().upper()}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--base", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--gcc", default="gcc")
    args = parser.parse_args()
    build(args.base, args.output, args.gcc)
