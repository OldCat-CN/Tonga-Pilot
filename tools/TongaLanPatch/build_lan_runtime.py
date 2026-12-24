#!/usr/bin/env python3
"""Build the Tonga runtime LAN-mode patch.

The input must be the verified Tonga.dll V9 build (the file currently shipped
by BFV-Tonga-Toolkit / Tonga-Pilot).  The script compiles the C payload with
MinGW GCC, relocates it into a new executable PE section, and rewires the two
worker function pointers used by the network startup path.  Existing online
behavior is preserved: the injected workers call the original workers unless
a valid lan-mode.bin is present.
"""
from __future__ import annotations

import argparse
import hashlib
import shutil
import struct
import subprocess
import sys
import tempfile
from pathlib import Path

BASE_SIZE = 9_426_944
BASE_SHA256 = "B0B155E1554CAB009686973AEA4D479A4BF5E4B1A21AABB69D99AA421F935DC8"
MARKER = b"TongaPilot-LAN-runtime-v1"

# RVA layout in Tonga.dll V9.
EXTERNALS = {
    "root": 0x7E9670,
    "original_client_worker": 0x124DD0,
    "original_host_worker": 0x11D0F0,
    "__imp_GetEnvironmentVariableW": 0x5472A8,
    "__imp_GetSystemTimeAsFileTime": 0x547310,
    "__imp__wfopen": 0x547D48,
    "__imp_fread": 0x547D20,
    "__imp_fclose": 0x547CC0,
}
PATCH_SITES = {
    # (instruction RVA, next-instruction RVA, stub symbol)
    "client": (0x12B03B, 0x12B042, "lan_client_worker"),
    "host": (0x12B104, 0x12B10B, "lan_host_worker"),
}


def align(value: int, alignment: int) -> int:
    return (value + alignment - 1) & ~(alignment - 1)


class Coff:
    """Minimal AMD64 COFF reader for the sections produced by MinGW GCC."""

    def __init__(self, path: Path) -> None:
        self.data = path.read_bytes()
        machine, count, _, symoff, syms, opt, _ = struct.unpack_from("<HHIIIHH", self.data, 0)
        if machine != 0x8664 or opt:
            raise ValueError("Expected an AMD64 COFF object without optional header")
        strings = symoff + syms * 18
        self.symbols: dict[int, tuple[str, int, int]] = {}
        i = 0
        while i < syms:
            at = symoff + i * 18
            raw, value, section, _, _, aux = struct.unpack_from("<8sIhHBB", self.data, at)
            if raw[:4] == b"\0" * 4:
                pos = strings + struct.unpack_from("<I", raw, 4)[0]
                name = self.data[pos:self.data.index(b"\0", pos)].decode()
            else:
                name = raw.rstrip(b"\0").decode()
            self.symbols[i] = (name, value, section)
            i += 1 + aux

        self.sections: dict[int, dict] = {}
        for i in range(count):
            at = 20 + i * 40
            raw, _, _, size, ptr, rel, _, nr, _, _ = struct.unpack_from("<8sIIIIIIHHI", self.data, at)
            name = raw.rstrip(b"\0").decode()
            if name.startswith("/") and name[1:].isdigit():
                pos = strings + int(name[1:])
                name = self.data[pos:self.data.index(b"\0", pos)].decode()
            relocations = [struct.unpack_from("<IIH", self.data, rel + j * 10) for j in range(nr)]
            self.sections[i + 1] = {
                "name": name,
                "data": self.data[ptr:ptr + size],
                "relocations": relocations,
            }

    def link(self, layout: dict[int, int], externals: dict[str, int]) -> dict[int, bytes]:
        result: dict[int, bytes] = {}
        for section, row in self.sections.items():
            data = bytearray(row["data"])
            if section in layout:
                base = layout[section]
                for offset, symbol_index, kind in row["relocations"]:
                    name, value, target_section = self.symbols[symbol_index]
                    if target_section > 0:
                        target = layout[target_section] + value
                    elif name in externals:
                        target = externals[name]
                    else:
                        raise ValueError(f"Unresolved COFF symbol {name!r}")
                    if kind == 3:
                        value = target + struct.unpack_from("<I", data, offset)[0]
                        struct.pack_into("<I", data, offset, value)
                    elif kind == 4:
                        value = target + struct.unpack_from("<i", data, offset)[0] - (base + offset + 4)
                        struct.pack_into("<i", data, offset, value)
                    else:
                        raise ValueError(f"Unsupported COFF relocation {kind:#x}")
                result[section] = bytes(data)
            elif row["data"]:
                if row["name"] not in (".drectve", ".llvm_addrsig", ".rdata$zzz"):
                    raise ValueError(f"Unplaced non-empty COFF section {row['name']}")
        return result


class PE:
    def __init__(self, data: bytearray) -> None:
        self.data = data
        self.pe = struct.unpack_from("<I", data, 0x3C)[0]
        self.sections_count = struct.unpack_from("<H", data, self.pe + 6)[0]
        self.opt = self.pe + 24
        self.opt_size = struct.unpack_from("<H", data, self.pe + 20)[0]
        self.section_table = self.opt + self.opt_size
        self.sections: list[dict] = []
        for i in range(self.sections_count):
            at = self.section_table + i * 40
            raw, vsize, va, size, ptr = struct.unpack_from("<8sIIII", data, at)
            self.sections.append(
                {
                    "name": raw.rstrip(b"\0").decode(),
                    "vsize": vsize,
                    "va": va,
                    "size": size,
                    "ptr": ptr,
                }
            )

    def find_section(self, name: str) -> dict:
        for section in self.sections:
            if section["name"] == name:
                return section
        raise ValueError(f"Missing section {name}")

    def rva_to_offset(self, rva: int) -> int:
        for section in self.sections:
            if section["va"] <= rva < section["va"] + section["size"]:
                return section["ptr"] + rva - section["va"]
        raise ValueError(f"RVA {rva:#x} does not map to file data")


def sha256(path: Path) -> str:
    return hashlib.sha256(path.read_bytes()).hexdigest().upper()


def compile_payload(source: Path, gcc: str, out_obj: Path, *, extra_flags=()) -> None:
    command = [
        gcc,
        "-c",
        "-O2",
        "-ffreestanding",
        "-fno-asynchronous-unwind-tables",
        "-fno-unwind-tables",
        "-fno-exceptions",
        "-fno-stack-protector",
        "-mno-red-zone",
        "-fno-ident",
        *extra_flags,
        "-o",
        str(out_obj),
        str(source),
    ]
    subprocess.run(command, check=True)


def build(base: Path, source: Path, output: Path, gcc: str) -> dict:
    data = bytearray(base.read_bytes())
    if len(data) != BASE_SIZE or hashlib.sha256(data).hexdigest().upper() != BASE_SHA256:
        raise ValueError("Input Tonga.dll is not the verified V9 base (size/SHA-256 mismatch)")

    with tempfile.TemporaryDirectory(prefix="tonga-lan-build-") as temp_dir:
        obj = Path(temp_dir) / "lan_runtime.o"
        compile_payload(source, gcc, obj)
        coff = Coff(obj)

    pe = PE(data)
    text_index = next(i for i, row in coff.sections.items() if row["name"] == ".text")
    rdata_index = next(i for i, row in coff.sections.items() if row["name"] == ".rdata")
    text = coff.sections[text_index]
    rdata = coff.sections[rdata_index]
    if not text["data"] or not rdata["data"]:
        raise ValueError("Payload has no .text or .rdata data")

    rdata_offset = align(len(text["data"]), 16)
    payload_size = rdata_offset + len(rdata["data"])
    new_va = align(struct.unpack_from("<I", data, pe.opt + 56)[0], 0x1000)
    layouts = {
        text_index: new_va,
        rdata_index: new_va + rdata_offset,
    }
    linked = coff.link(layouts, EXTERNALS)
    payload = bytearray(payload_size)
    payload[0:len(linked[text_index])] = linked[text_index]
    payload[rdata_offset:rdata_offset + len(linked[rdata_index])] = linked[rdata_index]

    if MARKER not in payload:
        raise ValueError("Runtime marker missing from payload")

    # Section header room and file layout.
    if pe.sections_count * 40 + pe.section_table + 40 > 0x400:
        raise ValueError("No room for another section header")
    raw_offset = align(len(data), 0x200)
    raw_size = align(payload_size, 0x200)
    data.extend(b"\0" * (raw_offset - len(data)))
    data.extend(payload)
    data.extend(b"\0" * (raw_size - len(payload)))

    # Add the section header.
    header_at = pe.section_table + pe.sections_count * 40
    struct.pack_into(
        "<8sIIIIIIHHI",
        data,
        header_at,
        b".tglan\0\0",
        payload_size,
        new_va,
        raw_size,
        raw_offset,
        0,
        0,
        0,
        0,
        0x60000020,
    )
    struct.pack_into("<H", data, pe.pe + 6, pe.sections_count + 1)

    # SizeOfCode and SizeOfImage.  SizeOfCode is informational but keep it
    # consistent with the new executable section.
    size_of_code = struct.unpack_from("<I", data, pe.opt + 4)[0]
    struct.pack_into("<I", data, pe.opt + 4, size_of_code + payload_size)
    new_size_of_image = align(new_va + payload_size, 0x1000)
    struct.pack_into("<I", data, pe.opt + 56, new_size_of_image)

    # Patch the two worker-pointer LEAs to our dispatch stubs.
    for site_name, (instruction_rva, next_rva, symbol) in PATCH_SITES.items():
        symbol_entry = next(
            (item for item in coff.symbols.values() if item[0] == symbol), None
        )
        if symbol_entry is None:
            raise ValueError(f"Missing payload symbol {symbol}")
        symbol_name, symbol_value, symbol_section = symbol_entry
        if symbol_section != text_index:
            raise ValueError(f"Payload symbol {symbol_name} is not in .text")
        target = new_va + symbol_value
        displacement = target - next_rva
        offset = pe.rva_to_offset(instruction_rva)
        if data[offset:offset + 3] != b"\x48\x8d\x05":
            raise ValueError(f"Unexpected bytes at {site_name} worker site")
        struct.pack_into("<i", data, offset + 3, displacement)

    output.write_bytes(data)
    return {
        "output_size": len(data),
        "output_sha256": hashlib.sha256(data).hexdigest().upper(),
        "section_va": new_va,
        "section_size": payload_size,
        "marker": MARKER.decode(),
    }


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--base", type=Path, required=True, help="verified Tonga.dll V9 base")
    parser.add_argument("--source", type=Path, required=True, help="lan_runtime.c")
    parser.add_argument("--output", type=Path, required=True, help="new Tonga.dll")
    parser.add_argument("--gcc", help="path to x86_64-w64-mingw32-gcc")
    args = parser.parse_args()

    gcc = args.gcc or shutil.which("gcc") or shutil.which("x86_64-w64-mingw32-gcc")
    if not gcc:
        raise SystemExit("A MinGW GCC compiler is required (--gcc)")
    result = build(args.base, args.source, args.output, gcc)
    for key, value in result.items():
        print(f"{key}: {value}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
