"""Offline replay of the shipped roster and profile handlers with a verified BFV snapshot.

The native vehicle filter, inventory lookup and metadata setter run unchanged.
UI bindings, the allocator, disk and network boundaries use synthetic data.
"""
import argparse
import hashlib
import io
import struct
import unittest
from pathlib import Path

from unicorn import Uc, UC_ARCH_X86, UC_MODE_64, UC_HOOK_CODE
from unicorn.x86_const import (
    UC_X86_REG_RAX, UC_X86_REG_RCX, UC_X86_REG_RDX, UC_X86_REG_R8,
    UC_X86_REG_R9, UC_X86_REG_RSP, UC_X86_REG_RIP,
)

from build_lan_runtime import PE
from build_loadout_storage import EXTERNALS
from test_restrictions_native import SNAPSHOT_SHA256

GAME = 0x140000000
BASE = 0x180000000
RECEIVE, CHANGE, REBUILD = (BASE + n for n in (0x88F018, 0x88F36C, 0x88F9B5))
ENTITY, BUS, DATA, REF, PAGE, MESSAGE = range(0x120000, 0x126000, 0x1000)
SRC, OUT, ITEMS, DEST, ROWS = range(0x130000, 0x135000, 0x1000)
MGR, PROVIDER, EQUIPMENT, TARGETS, KEY = range(0x140000, 0x145000, 0x1000)
INV = MGR + 0x108
ALLOC, ERRNO, STOP, ORIGINAL, BUILD, STRNCPY = (0x200000, 0x150000, 0x100000,
                                               0x100100, 0x100200, 0x100300)
KIND, WIDGET = 0x144D7C120, 0x0A0CD912
SLOTS = ("Body", "Dressing", "LaunchTube", "MuzzleBrake", "CamoDressing")
PATH = r"C:\Local\TongaPilot\VehicleAppearance-"
SOLDIER = r"C:\Local\TongaPilot\LoadoutV6-"
LEGACY = r"C:\Roaming\TONGA\Profiles\LoadoutV6-"
RUNTIME = Path(__file__).resolve().parents[2] / "runtime" / "Tonga.dll"


def soldier_bank(generation, target):
    """Independent V6 fixture: primary weapon of the second inventory owner."""
    data = bytearray(struct.pack("<4I", 0x36475054, generation, 1, 0))
    data.extend(struct.pack("<I12xI36x", 201, 100 + target))
    checksum = 0x811C9DC5
    for byte in data:
        checksum = ((checksum ^ byte) * 0x1000193) & 0xffffffff
    struct.pack_into("<I", data, 12, checksum)
    return bytes(data)


class Replay(unittest.TestCase):
    def setUp(self):
        self.start_session({})

    def start_session(self, files):
        cpu = self.cpu = Uc(UC_ARCH_X86, UC_MODE_64)
        cpu.mem_map(0x100000, 0x200000)
        cpu.mem_map(BASE, 0xA00000)
        cpu.mem_map(GAME, 0x5000000)
        for section in PE(self.runtime).sections:
            if section["name"] in (".tgfix", ".tgstate", ".tglan"):
                start = section["ptr"]
                cpu.mem_write(BASE + section["va"], self.runtime[start:start + section["size"]])
        for offset, size in ((0xBC8860, 0x899), (0xBCB9D0, 0xA2), (0xF3D820, 0xC4),
                             (0x9E1710, 0x79), (0x9E1620, 0xE8), (0x9D8B80, 0xA9),
                             (0x32BCCA0, 0x78), (0x379DB10, 0x110)):
            start = self.game_pe.rva_to_offset(offset)
            cpu.mem_write(GAME + offset, self.game[start:start + size])
        self.events = []
        self.files = files
        self.local_root = r"C:\Local"
        self.saved = []
        self.reads = []
        self.inaccessible = set()
        self.before_move = None
        self.imports = {}
        self.short_write = False
        self.filter_event = None
        self.put(ERRNO, 2, 4)
        for i, (name, rva) in enumerate(EXTERNALS.items()):
            if name.startswith("__imp_"):
                stub = 0x101000 + i * 16
                self.imports[stub] = name[6:]
                self.put(BASE + rva, stub)
        self.put(0x1435235D0, STRNCPY)
        self.put(0x14465C590, MGR)
        self.put(0x144667578, PROVIDER)
        self.put(MGR, 0x143686E40)
        self.put(INV, 0x143652988)
        self.put(PROVIDER + 32, MGR)
        self.put(PROVIDER, 0x143681738)
        self.inventory()
        cpu.hook_add(UC_HOOK_CODE, self.step)

    def put(self, address, value, size=8):
        self.cpu.mem_write(address, value.to_bytes(size, "little"))

    def get(self, address, size=8):
        return int.from_bytes(self.cpu.mem_read(address, size), "little")

    def run_at(self, address, *args):
        sp = 0x1EFFF8
        self.put(sp, STOP)
        self.cpu.reg_write(UC_X86_REG_RSP, sp)
        for register, value in zip((UC_X86_REG_RCX, UC_X86_REG_RDX, UC_X86_REG_R8,
                                    UC_X86_REG_R9), args):
            self.cpu.reg_write(register, value)
        # Migration validates both legacy banks, both staging files and the
        # final pair before V6 copies up to 2048 records into its active bank.
        self.cpu.emu_start(address, STOP, count=15_000_000)
        self.assertEqual(self.cpu.reg_read(UC_X86_REG_RIP), STOP)
        return self.cpu.reg_read(UC_X86_REG_RAX)

    def text(self, address):
        data = bytes(self.cpu.mem_read(address, 1024))
        end = next(i for i in range(0, len(data), 2) if data[i:i+2] == b"\0\0")
        return data[:end].decode("utf-16-le")

    def file_api(self, name, x, y, z, w):
        if name == "malloc":
            self.assertLess(x, 0x100000)
            self.cpu.mem_write(ALLOC, b"\xcc" * x)
            return ALLOC
        if name == "free":
            self.assertEqual(x, ALLOC)
        elif name == "GetEnvironmentVariableW":
            root = {"LOCALAPPDATA": self.local_root, "APPDATA": r"C:\Roaming"}[self.text(x)]
            self.cpu.mem_write(y, (root + "\0").encode("utf-16-le"))
            return len(root)
        elif name == "MoveFileExW":
            source, dest = self.text(x), self.text(y)
            self.assertIn(dest, (SOLDIER + "A.bin", SOLDIER + "B.bin"))
            self.assertEqual(source, dest + ".tmp")
            self.assertEqual(z, 8)
            if self.before_move:
                self.before_move(dest)
            if dest in self.files:
                return 0
            self.files[dest] = self.files.pop(source)
            self.saved.append(dest)
            return 1
        elif name == "_errno":
            return ERRNO
        elif name == "_wfopen":
            self.path = self.text(x)
            self.assertIn(self.path, [base + f for base in (PATH, LEGACY, SOLDIER)
                                      for f in ("A.bin", "B.bin")] +
                          [SOLDIER + f for f in ("A.bin.tmp", "B.bin.tmp")])
            self.mode = self.text(y)
            self.assertIn(self.mode, ("rb", "wb"))
            if self.path.startswith(LEGACY):
                self.assertEqual(self.mode, "rb")
            if self.mode == "rb":
                self.reads.append(self.path)
            if self.path in self.inaccessible:
                self.put(ERRNO, 13, 4)
                return 0
            if self.mode == "rb" and self.path not in self.files:
                self.put(ERRNO, 2, 4)
                return 0
            self.stream = io.BytesIO(self.files[self.path] if self.mode == "rb" else b"")
            return 1
        elif name == "fread":
            data = self.stream.read(y * z)
            if data:
                self.cpu.mem_write(x, data)
            return len(data) // y
        elif name == "fwrite":
            data = self.cpu.mem_read(x, y * z)
            return self.stream.write(data[:25] if self.short_write else data) // y
        elif name == "fclose":
            if self.mode == "wb":
                self.files[self.path] = self.stream.getvalue()
                if not self.path.endswith(".tmp"):
                    self.saved.append(self.path)
            self.stream.close()
        elif name != "ferror":
            self.fail(name)
        return 0

    def step(self, cpu, address, size, unused):
        if address >= BASE and address != BASE + 0x2A8F80:
            return
        x, y, z, w, sp = (cpu.reg_read(r) for r in (
            UC_X86_REG_RCX, UC_X86_REG_RDX, UC_X86_REG_R8, UC_X86_REG_R9, UC_X86_REG_RSP))
        result = 0
        if address in self.imports:
            result = self.file_api(self.imports[address], x, y, z, w)
        elif address == BASE + 0x2A8F80:
            result = {RECEIVE: ORIGINAL, CHANGE: 0x1409E1710, REBUILD: BUILD}[x]
        elif address == ORIGINAL:
            self.events.append("original")
        elif address == BUILD:
            self.events.append("rebuild")
            result = 42
        elif address == STRNCPY:
            self.assertEqual(z, 48)
            cpu.mem_write(x, bytes(cpu.mem_read(y, z)).split(b"\0")[0].ljust(z, b"\0"))
            result = x
        elif address == 0x1409CF580:
            self.events.append("enqueue")
        elif address == 0x140569F30:
            self.assertEqual((x, y), (ENTITY + 0x40, self.kind))
            result = SRC
        elif address == 0x140BC8860:
            self.events.append("filter")
            if self.filter_event:
                self.filter_event()
            if self.kind == KIND:
                return
            self.put(DEST - 4, 1, 4)  # unchanged weapon branches
        elif address == 0x140BC2820:
            self.put(DEST - 4, 0, 4)
        elif address == 0x14056E5A0:
            result = int(x == y)
        elif address == 0x140BC0400:
            result = self.get(x)
        elif address == 0x140592AF0:
            self.put(x, y)
        elif address == 0x140570780:
            self.assertEqual(x, OUT + 24)
            n = self.get(DEST - 4, 4)
            self.put(DEST - 4, n + 1, 4)
            result = DEST + 8 * n
        elif address == 0x140BCBA80:
            self.events.append("unsubscribe")
            self.put(ENTITY + 0x88, 0, 1)
        elif address == 0x140BCE060:
            self.events.append(("published", y & 255, self.get(DEST - 4, 4)))
        elif address not in (0x140593550, 0x1423E18B0, 0x140AA8B20, 0x140AB05E0):
            return
        cpu.reg_write(UC_X86_REG_RAX, result)
        cpu.reg_write(UC_X86_REG_RIP, self.get(sp))
        cpu.reg_write(UC_X86_REG_RSP, sp + 8)

    def screen(self, n, kind=KIND, widget=WIDGET):
        self.kind = kind
        self.events.clear()
        for address, value in (
            (ENTITY, 0x1436B0AD0), (ENTITY + 32, BUS), (ENTITY + 40, DATA),
            (DATA + 8, 0x144D7D720), (BUS + 104, REF), (REF, 0x1439A0FC8),
            (REF + 16, PAGE), (PAGE + 8, 0x144D65330), (PAGE + 24, widget),
            (ENTITY + 56, kind), (ENTITY + 80, kind), (ENTITY + 64, 1),
            (ENTITY + 224, 1), (ENTITY + 128, OUT), (MESSAGE + 8, 0x144C6C930),
            (SRC + 8, kind), (SRC + 24, ITEMS), (OUT + 8, kind), (OUT + 24, DEST),
        ):
            self.put(address, value)
        self.put(ENTITY + 24, 8, 4)
        self.put(ENTITY + 88, 1, 1)
        self.put(ENTITY + 136, 1, 1)
        self.put(ENTITY + 140, 77)
        self.put(MESSAGE + 24, 77)
        self.put(ITEMS - 4, n, 4)
        self.put(DEST - 4, 0, 4)
        for i in range(n):
            row = ROWS + i * 80
            self.put(ITEMS + i * 8, row)
            self.put(row + 40, i + 1)
            self.put(row + 56, i + 100)
        self.put(KIND + 72, 5493, 2)
        self.put(KIND + 74, 5493, 2)

    def test_vehicle_filter_replays_current_input(self):
        for n in (15, 17, 10, 3):
            with self.subTest(n=n):
                self.screen(n)
                self.run_at(RECEIVE, ENTITY, MESSAGE)
                self.assertEqual(self.events, ["filter", "unsubscribe", ("published", 1, n)])
                self.assertEqual(self.cpu.mem_read(ITEMS, 8 * n), self.cpu.mem_read(DEST, 8 * n))

    def test_native_filter_excludes_invalid_and_unowned(self):
        self.screen(3)
        self.put(ROWS + 40, 0)
        self.put(ROWS + 80 + 56, 0)
        self.run_at(RECEIVE, ENTITY, MESSAGE)
        self.assertEqual(self.events[-1], ("published", 1, 1))
        self.assertEqual(self.get(DEST), ROWS + 160)

    def test_empty_and_replaced_request_fall_back(self):
        self.screen(1)
        self.put(ROWS + 40, 0)
        self.run_at(RECEIVE, ENTITY, MESSAGE)
        self.assertEqual(self.events, ["filter", "original"])
        self.screen(2)
        self.filter_event = lambda: self.put(ENTITY + 140, 99)
        self.run_at(RECEIVE, ENTITY, MESSAGE)
        self.assertEqual(self.events, ["filter", "original"])

    def test_wrong_widget_success_stale_and_invalid_bindings(self):
        for addr, value, width in (
            (PAGE + 24, WIDGET + 1, 4), (MESSAGE + 8, 0x144C6C9B0, 8),
            (MESSAGE + 24, 18, 4), (ENTITY + 136, 0, 1), (ENTITY + 224, 0, 8),
            (ENTITY + 80, KIND + 1, 8), (ENTITY + 128, SRC, 8),
            (ITEMS - 4, 0, 4), (ITEMS - 4, 65536, 4),
        ):
            with self.subTest(addr=addr):
                self.screen(2)
                self.put(addr, value, width)
                self.run_at(RECEIVE, ENTITY, MESSAGE)
                self.assertEqual(self.events, ["original"])

    def test_legacy_weapon_screens(self):
        for kind, widget in ((0x144D77420, 0x0A216ADD), (0x144D7C4A0, 0x0AC48675)):
            self.screen(2, kind, widget)
            self.run_at(RECEIVE, ENTITY, MESSAGE)
            self.assertEqual(self.events[-1], ("published", 1, 1))

    def inventory(self, shift=0):
        for addr, offset, stride, ids, asset in (
            (TARGETS, 8, 64, 3, 100), (EQUIPMENT, 48, 1720, 2, 200),
        ):
            self.put(INV + offset, addr)
            self.put(INV + offset + 8, addr + ids * stride)
            self.cpu.mem_write(addr, bytes(stride * ids))
            for i in range(ids):
                row = addr + i * stride
                item = (0x1000000 if offset == 48 else 0) + shift + i
                self.put(row, item, 4)
                self.put(row + 48, item, 4)
                self.put(row + 16, asset + i)
                self.put(row + 52, 1, 4)

    def select(self, slot=0, target=1, owner=0):
        key = self.run_at(GAME + 0x32BCCA0, slot)
        self.run_at(CHANGE, INV, 0x1000000 + owner, key, target)

    def select_weapon(self, target):
        self.cpu.mem_write(KEY, b"UISoldierWeaponSlot_Primary\0")
        self.run_at(CHANGE, INV, 0x1000001, KEY, target)

    def rebuild(self):
        self.events.clear()
        self.assertEqual(self.run_at(REBUILD, PROVIDER), 42)
        self.assertEqual(self.events, ["rebuild"])

    def slots(self, owner=0):
        row = EQUIPMENT + 1720 * owner
        return {bytes(self.cpu.mem_read(row + 64 + i * 52, 48)).split(b"\0")[0].decode():
                self.get(row + 112 + i * 52, 4) for i in range(self.get(row + 688, 4))}

    def test_distinct_vehicles_and_all_cosmetic_slots_survive_rebuild(self):
        for slot in range(len(SLOTS)):
            self.select(slot, slot % 3)
        self.select(0, 2, 1)
        self.assertEqual(len(self.saved), 6)
        self.inventory(17)
        self.rebuild()
        self.assertEqual(self.slots(), {"UIVehicleAppearanceSlot_" + k: 17 + i % 3
                                        for i, k in enumerate(SLOTS)})
        self.assertEqual(self.slots(1), {"UIVehicleAppearanceSlot_Body": 19})
        self.assertEqual(len(self.saved), 6)

    def test_replace_idempotent_and_clear(self):
        self.select()
        self.select()
        self.select(target=2)
        self.assertEqual(self.saved, [PATH + "A.bin", PATH + "B.bin"])
        self.select(target=0xffffffff)
        self.inventory(5)
        self.rebuild()
        self.assertEqual(self.slots(), {})

    def test_last_good_bank_survives_incomplete_write(self):
        self.select()
        self.short_write = True
        self.select(target=2)
        self.inventory(20)
        self.rebuild()
        self.assertEqual(self.slots(), {"UIVehicleAppearanceSlot_Body": 21})

    def test_restart_uses_newest_valid_bank_without_cached_state(self):
        self.select()
        self.select(target=2)
        self.start_session(dict(self.files))
        self.inventory(23)
        self.rebuild()
        self.assertEqual(self.slots(), {"UIVehicleAppearanceSlot_Body": 25})
        self.assertEqual(self.saved, [])
        bank = bytearray(self.files[PATH + "B.bin"])
        bank[32] ^= 2  # A different valid target, with the previous checksum.
        self.files[PATH + "B.bin"] = bytes(bank)
        self.start_session(dict(self.files))
        self.inventory(23)
        self.rebuild()
        self.assertEqual(self.slots(), {"UIVehicleAppearanceSlot_Body": 24})

    def test_missing_local_root_does_not_redirect_writes(self):
        for root in ("", "relative"):
            self.local_root = root
            self.select()
            self.select_weapon(2)
        self.assertEqual(self.saved, [])
        self.assertEqual(self.files, {})

    def test_unknown_or_ambiguous_target_does_not_replace_save(self):
        self.select()
        self.select(target=42)
        self.put(TARGETS + 128 + 16, 101)
        self.select(target=2)
        self.assertEqual(len(self.saved), 1)
        self.inventory()
        self.put(TARGETS + 128 + 16, 101)
        self.rebuild()
        self.assertEqual(self.slots(), {})

    def test_preexisting_room_choice_and_invalid_provider(self):
        self.select()
        self.inventory()
        self.put(PROVIDER + 32, 0)
        self.rebuild()
        self.assertEqual(self.slots(), {})
        self.put(PROVIDER + 32, MGR)
        self.run_at(0x1409E1620, EQUIPMENT + 8, self.run_at(GAME + 0x32BCCA0, 0), 2)
        self.rebuild()
        self.assertEqual(self.slots(), {"UIVehicleAppearanceSlot_Body": 2})

    def test_definition_and_count_are_not_cosmetics(self):
        self.select(5)
        self.select(6)
        self.assertEqual(self.saved, [])

    def test_weapon_and_vehicle_writes_are_independent(self):
        self.select_weapon(2)
        self.select()
        self.assertEqual(self.files[SOLDIER + "A.bin"], soldier_bank(1, 2))
        self.assertEqual(self.saved, [SOLDIER + "A.bin", PATH + "A.bin"])
        self.inventory(40)
        self.rebuild()
        self.assertEqual(self.slots(1), {"UISoldierWeaponSlot_Primary": 42})
        self.assertEqual(self.slots(), {"UIVehicleAppearanceSlot_Body": 41})

    def test_broken_banks_are_not_overwritten(self):
        self.files = {PATH + "A.bin": b"x", PATH + "B.bin": b"bad"}
        self.select()
        self.inventory()
        self.rebuild()
        self.assertEqual(self.slots(), {})
        self.assertEqual(self.saved, [])

    def test_legacy_pair_migrates_newest_first_and_continues_v6_sequence(self):
        legacy = {LEGACY + "A.bin": soldier_bank(12, 1),
                  LEGACY + "B.bin": soldier_bank(13, 2)}
        self.files.update(legacy)
        self.rebuild()
        self.assertEqual(self.slots(1), {"UISoldierWeaponSlot_Primary": 2})
        self.assertEqual(self.saved, [SOLDIER + "B.bin", SOLDIER + "A.bin"])
        for letter in ("A.bin", "B.bin"):
            self.assertEqual(self.files[SOLDIER + letter], legacy[LEGACY + letter])
        self.select_weapon(1)
        self.assertEqual(self.files[SOLDIER + "A.bin"], soldier_bank(14, 1))
        self.assertTrue(legacy.items() <= self.files.items())
        self.start_session(dict(self.files))
        self.inventory(30)
        self.rebuild()
        self.assertEqual(self.slots(1), {"UISoldierWeaponSlot_Primary": 31})
        self.assertEqual(self.saved, [])
        self.assertFalse(any(f.startswith(LEGACY) for f in self.reads))

    def test_migrate_on_first_weapon_edit_before_rebuild(self):
        old = soldier_bank(42, 1)
        self.files[LEGACY + "A.bin"] = old
        self.select_weapon(2)
        self.assertEqual(self.files, {LEGACY + "A.bin": old, SOLDIER + "A.bin": old,
                                      SOLDIER + "B.bin": soldier_bank(43, 2)})

    def test_legacy_checksum_failure_only_imports_valid_bank(self):
        damaged = bytearray(soldier_bank(20, 1))
        damaged[-1] ^= 1
        self.files = {LEGACY + "A.bin": bytes(damaged), LEGACY + "B.bin": soldier_bank(19, 2)}
        self.rebuild()
        self.assertEqual(self.slots(1), {"UISoldierWeaponSlot_Primary": 2})
        self.assertEqual(self.saved, [SOLDIER + "B.bin"])
        self.assertEqual(self.files[LEGACY + "A.bin"], bytes(damaged))

    def test_existing_local_history_wins_even_with_one_missing_bank(self):
        self.files = {SOLDIER + "B.bin": soldier_bank(1, 1),
                      LEGACY + "A.bin": soldier_bank(90, 2)}
        self.rebuild()
        self.assertEqual(self.slots(1), {"UISoldierWeaponSlot_Primary": 1})
        self.assertEqual(self.saved, [])
        self.assertFalse(any(f.startswith(LEGACY) for f in self.reads))

    def test_corrupt_or_unknown_local_format_is_preserved(self):
        files = {SOLDIER + "A.bin": b"future format", LEGACY + "B.bin": soldier_bank(9, 1)}
        self.files.update(files)
        self.rebuild()
        self.select_weapon(2)
        self.assertEqual(self.files, files)
        self.assertFalse(any(f.startswith(LEGACY) for f in self.reads))

    def test_unreadable_or_corrupt_legacy_does_not_seed_empty_local_history(self):
        self.files = {LEGACY + "A.bin": soldier_bank(40, 2)}
        self.inaccessible.add(LEGACY + "B.bin")
        self.select_weapon(1)
        self.assertEqual(self.saved, [])
        self.inaccessible.clear()
        self.files[LEGACY + "A.bin"] = b"damaged"
        self.select_weapon(2)
        self.assertEqual(self.saved, [])
        self.select()
        self.assertEqual(self.saved, [PATH + "A.bin"])

    def test_partial_migration_retries_after_restart(self):
        original = {LEGACY + "A.bin": soldier_bank(10, 1),
                    LEGACY + "B.bin": soldier_bank(9, 2)}
        self.files.update(original)
        self.short_write = True
        self.rebuild()
        self.assertEqual(self.saved, [])
        self.assertTrue(original.items() <= self.files.items())
        self.start_session(dict(self.files))
        self.rebuild()
        self.assertEqual(self.slots(1), {"UISoldierWeaponSlot_Primary": 1})
        self.assertEqual(self.saved, [SOLDIER + "A.bin", SOLDIER + "B.bin"])
        self.assertFalse(any(f.endswith(".tmp") for f in self.files))

    def test_failed_backup_copy_keeps_newest_generation(self):
        self.files = {LEGACY + "A.bin": soldier_bank(7, 1),
                      LEGACY + "B.bin": soldier_bank(8, 2)}
        self.inaccessible.add(SOLDIER + "A.bin.tmp")
        self.rebuild()
        self.assertEqual(self.slots(1), {"UISoldierWeaponSlot_Primary": 2})
        self.assertEqual(self.saved, [SOLDIER + "B.bin"])

    def test_concurrent_destination_creation_is_never_replaced(self):
        self.files[LEGACY + "A.bin"] = soldier_bank(9, 2)
        winner = soldier_bank(10, 1)
        self.before_move = lambda dest: self.files.update({dest: winner})
        self.rebuild()
        self.assertEqual(self.files[SOLDIER + "A.bin"], winner)
        self.assertEqual(self.saved, [])
        self.rebuild()
        self.assertEqual(self.slots(1), {"UISoldierWeaponSlot_Primary": 1})


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--game-snapshot", type=Path, required=True)
    parser.add_argument("--runtime", type=Path, default=RUNTIME)
    args, rest = parser.parse_known_args()
    Replay.game = args.game_snapshot.read_bytes()
    if hashlib.sha256(Replay.game).hexdigest().upper() != SNAPSHOT_SHA256:
        parser.error("Expected the verified offline BFV 3635338 snapshot")
    Replay.game_pe = PE(Replay.game)
    Replay.runtime = args.runtime.read_bytes()
    unittest.main(argv=["test_vehicle_appearance", *rest])
