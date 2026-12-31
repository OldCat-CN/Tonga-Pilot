"""Add server-only Firestorm PlayerManager methods to the verified V6 storage runtime."""
import argparse
import hashlib
import struct
import tempfile
from pathlib import Path

from build_factions_runtime import symbol
from build_lan_runtime import Coff, PE, align, compile_payload

BASE_SIZE = 9_451_520
BASE_SHA256 = "F998B712674812B512BB47E4FB0163CE37C8EA579ED7325BF059AC74BD6DFD92"
SITE = 0x2CECE7
ROSTER_TEAM_CHECK = 0x912310  # stats replay in the verified V6 storage image
EXTERNALS = {
    "register_methods": 0x2B49E0,
    "server_only": 0x2B4540,
    "check_integer": 0x370B20,
    "push_integer": 0x373720,
    "check_userdata": 0x3708D0,
    "check_entity": 0x2BEC80,
    "entity_mutex": 0x237C10,
    "lock_registry": 0x542816,
    "unlock_registry": 0x54281C,
    "resolve_entity": 0x237CF0,
    "created_begin": 0x7EB990,
    "created_end": 0x7EB998,
    "created_manager": 0x7EB9E0,
}


def build(base: Path, output: Path, compiler: str):
    original = base.read_bytes()
    if len(original) != BASE_SIZE or hashlib.sha256(original).hexdigest().upper() != BASE_SHA256:
        raise ValueError("Expected the verified V6 storage runtime")
    if output.resolve() == base.resolve():
        raise ValueError("Keep the verified input separate")
    data = bytearray(original)
    pe = PE(data)
    code = pe.sections[-1]
    if code["name"] != ".tglan" or code["ptr"] + code["size"] != len(data):
        raise ValueError("Unexpected final code section")
    at = pe.rva_to_offset(SITE)
    replay = pe.rva_to_offset(ROSTER_TEAM_CHECK)
    # This is only the reporting limit in roster_stats_common. The game
    # already supports Team1 through Team64 and owns damage resolution.
    if data[replay:replay+11] != bytes.fromhex("8b93481c000083fa107723"):
        raise ValueError("Unexpected roster replay team limit")
    data[replay+8] = 64
    table = pe.rva_to_offset(0x552CA0)
    if (data[at:at+5] != b"\xe8\xf4\x5c\xfe\xff" or
            not all(struct.unpack_from("<20Q", data, table)) or any(data[table+160:table+176])):
        raise ValueError("Unexpected PlayerManager method registration")
    with tempfile.TemporaryDirectory(prefix="tonga-firestorm-") as tmp:
        obj = Path(tmp) / "firestorm.o"
        compile_payload(Path(__file__).with_name("firestorm_runtime.c"), compiler, obj,
                        extra_flags=("-target", "x86_64-pc-windows-msvc", "-mcmodel=small",
                                     "-fno-strict-aliasing", "-fno-math-errno", "-Wall", "-Werror"))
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
    index, offset = symbol(coff, "register_firestorm")
    target = layout[index] + offset
    struct.pack_into("<i", data, at + 1, target - SITE - 5)
    allowed = set(range(at + 1, at + 5)) | set(range(code["ptr"] + code["vsize"], len(data)))
    allowed.add(replay + 8)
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
        raise ValueError("Unexpected change outside PlayerManager registration")
    output.write_bytes(data)
    print(f"{len(data)} bytes, SHA-256 {hashlib.sha256(data).hexdigest().upper()}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--base", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--compiler", required=True)
    args = parser.parse_args()
    build(args.base, args.output, args.compiler)
