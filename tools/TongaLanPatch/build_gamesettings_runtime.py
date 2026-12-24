"""Build the BFV GameSettings write and mainsettings readback runtime stage."""
import argparse
import hashlib
import struct
import tempfile
from pathlib import Path

from build_lan_runtime import Coff, PE, align, compile_payload

BASE_SIZE = 9_430_528
BASE_SHA256 = "03A2996CAF6ADB45C3CD32B16E76E47505CB35CB0FC6283C1FA62E017D580817"
ORIGINAL_ROOM_SETTINGS = 0x90C000
JSON_AT = 0x00A660
ORIGINAL_JSON_SERIALIZE = 0x012AE0
READBACK_SERIALIZE_CALL = 0x277382
PATCH_SITES = (0x286A1F, 0x28BE5A)
SECTION_NAME = ".tglan"
SECTION_VA = 0x90E000


def build(base: Path, output: Path, gcc: str):
    data = bytearray(base.read_bytes())
    if len(data) != BASE_SIZE or hashlib.sha256(data).hexdigest().upper() != BASE_SHA256:
        raise ValueError("Expected the verified Tonga-Admin-V9 + LAN + talent-reset runtime")
    if base.resolve() == output.resolve():
        raise ValueError("Keep the base runtime separate from the output")

    pe = PE(data)
    section = pe.sections[-1]
    if section["name"] != SECTION_NAME or section["va"] != SECTION_VA:
        raise ValueError("Unexpected runtime section layout")
    if section["ptr"] + section["size"] != len(data):
        raise ValueError("The injected section is not the final file section")

    with tempfile.TemporaryDirectory(prefix="tonga-gamesettings-") as tmp:
        obj = Path(tmp) / "gamesettings.o"
        compile_payload(
            Path(__file__).with_name("gamesettings_runtime.c"),
            gcc,
            obj,
            extra_flags=("-fno-strict-aliasing", "-mcmodel=small"),
        )
        coff = Coff(obj)
    symbol_entry = next(
        (s for s in coff.symbols.values() if s[0] == "gamesettings_hook"),
        None,
    )
    readback_symbol = next(
        (s for s in coff.symbols.values() if s[0] == "settings_readback_hook"),
        None,
    )
    if symbol_entry is None or readback_symbol is None:
        raise ValueError("Missing GameSettings payload symbols")
    _, entry, text_index = symbol_entry
    _, readback_entry, readback_section = readback_symbol
    if readback_section != text_index:
        raise ValueError("Readback hook is not in the payload text section")
    text = coff.sections[text_index]
    if any(kind != 4 for _, _, kind in text["relocations"]):
        raise ValueError("Expected only image-relative calls and references")
    rdata_index = next(
        (index for index, row in coff.sections.items() if row["name"] == ".rdata"),
        None,
    )
    if rdata_index is None:
        raise ValueError("Missing constant data paragraph")
    rdata = coff.sections[rdata_index]

    offset = align(section["vsize"], 16)
    code_rva = section["va"] + offset
    rdata_rva = code_rva + align(len(text["data"]), 16)
    linked = coff.link(
        {text_index: code_rva, rdata_index: rdata_rva},
        {
            "original_room_settings": ORIGINAL_ROOM_SETTINGS,
            "json_at": JSON_AT,
            "original_json_serialize": ORIGINAL_JSON_SERIALIZE,
        },
    )
    payload = linked[text_index].ljust(align(len(text["data"]), 16), b"\0") + linked[rdata_index]
    size = offset + len(payload)
    raw_size = align(size, 0x200)
    if section["ptr"] + raw_size > len(data):
        data.extend(b"\0" * (section["ptr"] + raw_size - len(data)))
    data[section["ptr"] + offset:section["ptr"] + offset + len(payload)] = payload

    header = pe.section_table + (pe.sections_count - 1) * 40
    struct.pack_into("<I", data, header + 8, size)
    struct.pack_into("<I", data, header + 16, raw_size)

    old_code_size, = struct.unpack_from("<I", data, pe.opt + 4)
    struct.pack_into("<I", data, pe.opt + 4, old_code_size + size - section["vsize"])
    old_image_size, = struct.unpack_from("<I", data, pe.opt + 56)
    new_image_size = align(section["va"] + size, 0x1000)
    if new_image_size > old_image_size:
        struct.pack_into("<I", data, pe.opt + 56, new_image_size)

    hook_rva = code_rva + entry
    readback_hook_rva = code_rva + readback_entry
    for site in PATCH_SITES:
        offset = pe.rva_to_offset(site)
        if data[offset:offset + 3] != b"\x48\x8d\x05":
            raise ValueError(f"Unexpected room-settings call site at {site:#x}")
        struct.pack_into("<i", data, offset + 3, hook_rva - (site + 7))

    call_offset = pe.rva_to_offset(READBACK_SERIALIZE_CALL)
    if data[call_offset] != 0xE8:
        raise ValueError("Unexpected mainsettings serializer call site")
    original_target = READBACK_SERIALIZE_CALL + 5 + struct.unpack_from(
        "<i", data, call_offset + 1
    )[0]
    if original_target != ORIGINAL_JSON_SERIALIZE:
        raise ValueError("Unexpected mainsettings serializer target")
    struct.pack_into(
        "<i",
        data,
        call_offset + 1,
        readback_hook_rva - (READBACK_SERIALIZE_CALL + 5),
    )

    output.write_bytes(data)
    print(f"{len(data)} bytes, SHA-256 {hashlib.sha256(data).hexdigest().upper()}")

    # Validate the final PE mapping and all patched call-site targets.
    final = PE(data)
    final_section = final.sections[-1]
    if final_section["vsize"] != size or final_section["size"] != raw_size:
        raise ValueError("Written section header does not match the payload")
    if hook_rva != code_rva + entry or readback_hook_rva != code_rva + readback_entry:
        raise ValueError("Hook RVA mismatch")
    for site in PATCH_SITES:
        at = final.rva_to_offset(site)
        target = site + 7 + struct.unpack_from("<i", data, at + 3)[0]
        if target != hook_rva:
            raise ValueError(f"Patch site {site:#x} does not target the hook")
    at = final.rva_to_offset(READBACK_SERIALIZE_CALL)
    target = READBACK_SERIALIZE_CALL + 5 + struct.unpack_from("<i", data, at + 1)[0]
    if target != readback_hook_rva:
        raise ValueError("Main settings serializer does not target the readback hook")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--base", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--gcc", default="gcc")
    args = parser.parse_args()
    build(args.base, args.output, args.gcc)
