"""Execute the shipped restriction payload with synthetic game data, fully offline."""
import argparse
import struct
import tempfile
import unittest
from pathlib import Path

from unicorn import Uc, UC_ARCH_X86, UC_MODE_64, UC_HOOK_CODE
from unicorn.x86_const import (
    UC_X86_REG_RAX, UC_X86_REG_RCX, UC_X86_REG_RDX, UC_X86_REG_R8,
    UC_X86_REG_R9, UC_X86_REG_RSP,
)

from build_lan_runtime import Coff, PE

BASE = 0x180000000
RUNTIME = Path(__file__).resolve().parents[2] / "runtime/Tonga.dll"
TARGETS = (0x1409E71C0, 0x140AA4CF0, 0x140AA4F60, 0x140CAE740, 0x140AD3230)
PREFIXES = ("4057415441574883", "4055535657415441", "4c894c2420535741",
            "4055535657415648", "48895c2418565741")
EXTRA_PREFIXES = {0x140B2F140: "40555657488bec48"}
REGISTER, RESOLVE = BASE + 0x2A8E10, BASE + 0x2A8F80
LOOKUP, SET_BOOL = 0x101000, 0x14056E430
STOP, STACK = 0x102000, 0x11EFF8
ENTITY, ITEM, ASSET, SYNCED, REGISTRY, VTABLE, PROPERTY, VALUE = (
    0x104000, 0x105000, 0x106000, 0x107000, 0x108000, 0x109000, 0x10A000, 0x10B000)
# Names and ClassId bounds decoded from BFV 3635338's TypeInfo records.
# SoldierWeaponUnlockAsset is ID 450 alone. It is not the generic unlock base.
TYPES = {0x144D77620: (4129, 4132), 0x144D776A0: (4128, 4132),
         0x144D77CA0: (4115, 4117), 0x144D77120: (4134, 4138),
         0x144E86660: (432, 450), 0x144F41FC0: (450, 450),
         0x144D54B60: (330, 330), 0x144D549E0: (332, 332)}
VALID_PROPERTY, VALID_VALUE = 0x10D000, 0x10E000
RULE_PROPERTY, RULE_VALUE = 0x112000, 0x113000
EQUIPPED_PROPERTY, EQUIPPED_VALUE = 0x114000, 0x115000
SYNC_CALLERS = (0x140B81A85, 0x140B87F4C, 0x140BD381D, 0x1409B9AD0)
RULE_LAYOUT = {0x140CA6B2E: 0xEAE28789, 0x140CA6B49: 0xD8,
               0x140B29453: 0x27952D4A}
BYTE_LAYOUT = {0x140B29477: 0x38, 0x140B2F18C: 0xFF,
               0x140B2F18D: 0x50, 0x140B2F18E: 0x70}
ROOT, SESSION, INFO = 0x116000, 0x117000, 0x118000
ROOT_GLOBAL, GAME_INFO_CALLER = BASE + 0x7E9670, 0x140B2F18F
RULE_OWNER, RULE_OWNER_VALUE, RULE_ARRAY, RULE_ENTRY = 0x130000, 0x131000, 0x132008, 0x133000
RULE_GUIDS, OTHER_ASSET = 0x134008, 0x135000
ENV_IMPORT, WFOPEN_IMPORT, FCLOSE_IMPORT = (
    BASE + 0x5472A8, BASE + 0x547D48, BASE + 0x547CC0)


class RestrictionTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.image = RUNTIME.read_bytes()
        cls.pe = PE(cls.image)

    def map(self, address, size=1):
        for page in range(address & ~4095, (address + size + 4095) & ~4095, 4096):
            if page not in self.mapped:
                self.cpu.mem_map(page, 4096)
                self.mapped.add(page)

    def put(self, address, value, fmt="<Q"):
        self.map(address, struct.calcsize(fmt))
        self.cpu.mem_write(address, struct.pack(fmt, value))

    def get(self, address, fmt="<Q"):
        return struct.unpack(fmt, self.cpu.mem_read(address, struct.calcsize(fmt)))[0]

    def code(self, address, data=b"\xc3"):
        self.map(address, len(data))
        self.cpu.mem_write(address, data)

    def call(self, address, *args, caller=STOP):
        self.map(caller)
        self.put(STACK, caller)
        for reg, value in zip((UC_X86_REG_RCX, UC_X86_REG_RDX, UC_X86_REG_R8, UC_X86_REG_R9), args):
            self.cpu.reg_write(reg, value)
        for i, value in enumerate(args[4:]):
            self.put(STACK + 0x28 + i * 8, value)
        self.cpu.reg_write(UC_X86_REG_RSP, STACK)
        self.cpu.emu_start(address, caller, count=20000)
        self.assertEqual(self.cpu.reg_read(UC_X86_REG_RSP), STACK + 8, "balanced Win64 frame")
        return self.cpu.reg_read(UC_X86_REG_RAX)

    def typed(self, obj, type_address, child_id=None):
        self.map(obj, 0x200)
        descriptor = obj + 0x180
        self.put(obj + 8, descriptor)
        self.put(descriptor + 0x48, child_id or TYPES[type_address][0], "<H")

    def on_call(self, cpu, address, size, data):
        rcx, rdx = cpu.reg_read(UC_X86_REG_RCX), cpu.reg_read(UC_X86_REG_RDX)
        rsp = cpu.reg_read(UC_X86_REG_RSP)
        if address == REGISTER:
            self.registrations.append((rcx, rdx))
        elif address == RESOLVE:
            cpu.reg_write(UC_X86_REG_RAX, self.originals.get(rcx, 0))
        elif address == LOOKUP:
            self.lookups.append(rdx)
            cpu.reg_write(UC_X86_REG_RAX, self.assets.get(self.get(rdx), 0))
        elif address == SET_BOOL:
            self.writes.append((rcx, self.get(rdx, "<B")))
            self.put(self.get(self.get(rcx) + 0x38), self.get(rdx, "<B"), "<B")
        elif address == self.stubs[0]:
            cpu.reg_write(UC_X86_REG_RAX, self.asset_rules.get(rcx, self.rule))
        elif address in self.stubs[1:3]:
            count = 6 if address == self.stubs[1] else 7
            args = [cpu.reg_read(reg) for reg in (UC_X86_REG_RCX, UC_X86_REG_RDX, UC_X86_REG_R8, UC_X86_REG_R9)]
            args.extend(self.get(rsp + 0x28 + i * 8, "<Q" if count == 7 and i == 0 else "<B")
                        for i in range(count - 4))
            self.forwarded.append(args)
            cpu.reg_write(UC_X86_REG_RAX, 0x987654321)
        elif address == self.stubs[3]:
            self.native_calls += 1
            self.put(VALUE, self.native_selectable, "<B")
            self.put(VALID_VALUE, self.native_valid, "<B")
            self.put(RULE_VALUE, self.native_rule_locked, "<B")
            self.put(EQUIPPED_VALUE, self.native_equipped, "<B")
        elif address == self.stubs[4]:
            self.info_calls += 1
            if rdx:
                cpu.mem_write(rdx, self.native_info)
        elif address == self.import_stubs[0]:
            cpu.mem_write(rdx, "C:\\App".encode("utf-16le") + b"\0\0")
            cpu.reg_write(UC_X86_REG_RAX, 6)
        elif address == self.import_stubs[1]:
            self.mod_file_opens += 1
            cpu.reg_write(UC_X86_REG_RAX, 1 if self.mods_active else 0)
        elif address == self.import_stubs[2]:
            cpu.reg_write(UC_X86_REG_RAX, 0)

    def setUp(self):
        self.cpu = Uc(UC_ARCH_X86, UC_MODE_64)
        image_size = struct.unpack_from("<I", self.image, self.pe.opt + 56)[0]
        self.cpu.mem_map(BASE, image_size)
        self.mapped = set(range(BASE, BASE + image_size, 4096))
        for section in self.pe.sections:
            address = BASE + section["va"]
            self.cpu.mem_write(address, self.image[section["ptr"]:section["ptr"] + section["size"]])
        self.map(0x100000, 0x20000)
        self.registrations, self.writes, self.lookups, self.forwarded = [], [], [], []
        self.originals, self.assets = {}, {}
        self.asset_rules = {}
        self.rule, self.native_selectable, self.native_valid, self.native_calls = 0, 1, 1, 0
        self.native_rule_locked = 0
        self.native_equipped = 0
        self.info_calls = 0
        self.native_info = bytes(32)
        self.mods_active, self.mod_file_opens = False, 0
        self.stubs = [0x103000 + i * 16 for i in range(5)]
        self.import_stubs = [0x10C000 + i * 16 for i in range(3)]
        for address in (REGISTER, RESOLVE, LOOKUP, SET_BOOL, *self.stubs, *self.import_stubs):
            self.code(address)
            self.cpu.hook_add(UC_HOOK_CODE, self.on_call, begin=address, end=address)
        for slot, stub in zip((ENV_IMPORT, WFOPEN_IMPORT, FCLOSE_IMPORT), self.import_stubs):
            self.put(slot, stub)
        # Equipment registration remains independent on an unknown rule layout.
        self.map(0x1409E3BA0)
        for address, prefix in zip(TARGETS, PREFIXES):
            self.code(address, bytes.fromhex(prefix))
        for address, prefix in EXTRA_PREFIXES.items():
            self.code(address, bytes.fromhex(prefix))
        for address, value in RULE_LAYOUT.items():
            self.put(address, value, "<I")
        for address, value in BYTE_LAYOUT.items():
            self.put(address, value, "<B")
        for caller, target in ((0x140AA4DEB, TARGETS[0]), (0x140AA4E70, TARGETS[0]),
                               (0x140AA50D4, TARGETS[0]), (0x140B81A85, TARGETS[1]),
                               *((caller, TARGETS[1]) for caller in SYNC_CALLERS[1:]),
                               (0x140B81E99, TARGETS[2])):
            self.code(caller - 5, b"\xe8" + struct.pack("<i", target - caller))
        at = self.pe.rva_to_offset(0x2941C0)
        self.install = BASE + 0x2941C5 + struct.unpack_from("<i", self.image, at + 1)[0]
        self.call(self.install, 0x140DD3E40, BASE + 0x294290)
        self.assertEqual(self.registrations[0], (0x140DD3E40, BASE + 0x294290))
        self.assertEqual([x[0] for x in self.registrations[1:]], list(TARGETS))
        self.hooks = dict(self.registrations[1:])
        for (target, callback), original in zip(self.registrations[1:], self.stubs):
            self.originals[callback] = original
            self.code(target, b"\x48\xb8" + struct.pack("<Q", callback) + b"\xff\xe0")
        for address, (first, last) in TYPES.items():
            self.put(address + 0x48, first, "<H")
            self.put(address + 0x4A, last, "<H")
        self.put(0x14464C1F0, SYNCED)
        self.cpu.mem_write(SYNCED, b"\x01" * 0x200)
        self.put(0x144765048, REGISTRY)
        self.put(REGISTRY, VTABLE)
        self.put(VTABLE + 0x48, LOOKUP)
        self.put(ENTITY + 0x90, ITEM)
        self.put(ENTITY + 0xB0, PROPERTY)
        self.put(PROPERTY + 0x38, VALUE)
        self.put(ENTITY + 0xA8, VALID_PROPERTY)
        self.put(VALID_PROPERTY + 0x38, VALID_VALUE)
        self.put(ENTITY + 0xD8, RULE_PROPERTY)
        self.put(RULE_PROPERTY + 0x38, RULE_VALUE)
        self.put(ENTITY + 0xB8, EQUIPPED_PROPERTY)
        self.put(EQUIPPED_PROPERTY + 0x38, EQUIPPED_VALUE)
        self.put(0x144669308, 0)
        self.put(ROOT_GLOBAL, ROOT)
        self.put(ROOT + 0x58, SESSION)
        self.put(ROOT + 0x90, 4, "<I")

    def roster(self):
        before = bytes(self.cpu.mem_read(ENTITY, 0x100))
        self.call(self.hooks[TARGETS[3]], ENTITY)
        self.assertEqual(self.native_calls, 1)
        self.assertEqual(bytes(self.cpu.mem_read(ENTITY, 0x100)), before,
                         "preserve entity pointers, ownership and equipped state")
        return self.get(VALUE, "<B")

    def equipment(self, ui_type, asset_type, offset, child_id=None):
        self.typed(ITEM, ui_type, child_id)
        self.typed(ASSET, asset_type)
        self.put(ITEM + offset, 0x1234)
        self.assets[0x1234] = ASSET

    def restriction_db(self, listed, count=1, guid_count=1, guid=0x5678):
        self.put(0x144669308, RULE_OWNER)
        self.put(RULE_OWNER + 0x20, RULE_OWNER_VALUE)
        self.put(RULE_OWNER_VALUE + 0x20, RULE_ARRAY)
        self.put(RULE_ARRAY - 4, count, "<I")
        self.put(RULE_ARRAY, RULE_ENTRY)
        self.put(RULE_ENTRY + 0x28, RULE_GUIDS)
        self.put(RULE_GUIDS - 4, guid_count, "<I")
        self.put(RULE_GUIDS, guid)
        if listed:
            self.assets[guid] = listed
        else:
            self.assets.pop(guid, None)

    def test_registration_layout_guard(self):
        self.registrations.clear()
        self.code(TARGETS[0], b"\0" * 8)
        self.call(self.install, 1, 2)
        self.assertEqual(self.registrations, [(1, 2)])

    def test_registration_callsite_guard(self):
        for address, prefix in zip(TARGETS, PREFIXES):
            self.code(address, bytes.fromhex(prefix))
        self.code(0x140B81A80, b"\x90" * 5)
        self.registrations.clear()
        self.call(self.install, 1, 2)
        self.assertEqual(self.registrations, [(1, 2)])

    def test_registration_rule_output_guard(self):
        # Restore guarded entries after the fixture has installed its jumps.
        for address, prefix in zip(TARGETS, PREFIXES):
            self.code(address, bytes.fromhex(prefix))
        for address, value in RULE_LAYOUT.items():
            self.put(address, value ^ 1, "<I")
            self.registrations.clear()
            self.call(self.install, 1, 2)
            self.assertEqual(self.registrations, [(1, 2)])
            self.put(address, value, "<I")

    def test_registration_game_info_layout_guard(self):
        for address, prefix in zip(TARGETS, PREFIXES):
            self.code(address, bytes.fromhex(prefix))
        for address, value in BYTE_LAYOUT.items():
            with self.subTest(address=hex(address)):
                self.put(address, value ^ 1, "<B")
                self.registrations.clear()
                self.call(self.install, 1, 2)
                self.assertEqual(self.registrations, [(1, 2)])
                self.put(address, value, "<B")
        for address, prefix in EXTRA_PREFIXES.items():
            self.code(address, b"\0" * 8)
            self.registrations.clear()
            self.call(self.install, 1, 2)
            self.assertEqual(self.registrations, [(1, 2)])
            self.code(address, bytes.fromhex(prefix))

    def test_only_native_removal_checks_promote_forbidden(self):
        for result in (0, 1, 2, 3):
            self.rule = result
            for caller in (0x140AA4DEB, 0x140AA4E70, 0x140AA50D4, STOP, 0x140849C01):
                with self.subTest(result=result, caller=hex(caller)):
                    expected = 2 if result == 1 and caller in (0x140AA4DEB, 0x140AA4E70, 0x140AA50D4) else result
                    self.assertEqual(self.call(self.hooks[TARGETS[0]], ASSET, caller=caller), expected)

    def test_uncovered_unlock_ignores_forbidden_result(self):
        self.typed(ASSET, 0x144E86660, 446)
        self.typed(OTHER_ASSET, 0x144E86660, 446)
        self.restriction_db(OTHER_ASSET)
        for result in (1, 2, 3):
            self.rule = result
            for caller in (STOP, 0x140AA4DEB, 0x140AA4E70, 0x140AA50D4, 0x140849C01):
                with self.subTest(result=result, caller=hex(caller)):
                    self.assertEqual(self.call(self.hooks[TARGETS[0]], ASSET, caller=caller), 0)
        self.rule = 0
        self.assertEqual(self.call(self.hooks[TARGETS[0]], ASSET), 0)

    def test_covered_unlock_retains_native_result_and_removal(self):
        self.typed(ASSET, 0x144F41FC0)
        self.restriction_db(ASSET)
        for result in (0, 1, 2, 3):
            self.rule = result
            self.assertEqual(self.call(self.hooks[TARGETS[0]], ASSET), result)
            expected = 2 if result == 1 else result
            self.assertEqual(self.call(self.hooks[TARGETS[0]], ASSET, caller=0x140AA4DEB), expected)

    def test_non_unlock_asset_keeps_native_rule_result(self):
        self.typed(ASSET, 0x144D549E0)
        self.typed(OTHER_ASSET, 0x144E86660)
        self.restriction_db(OTHER_ASSET)
        self.rule = 1
        self.assertEqual(self.call(self.hooks[TARGETS[0]], ASSET), 1)

    def test_incomplete_rule_table_keeps_native_result(self):
        self.typed(ASSET, 0x144F41FC0)
        self.typed(OTHER_ASSET, 0x144F41FC0)
        self.rule = 1
        cases = []
        self.restriction_db(OTHER_ASSET)
        cases.append(("missing registry", 0x144669308, 0, None))
        cases.append(("missing owner field", RULE_OWNER + 0x20, 0, None))
        cases.append(("missing rules array", RULE_OWNER_VALUE + 0x20, 0, None))
        cases.append(("empty rule count", RULE_ARRAY - 4, 0, "<I"))
        cases.append(("oversized rule count", RULE_ARRAY - 4, 65, "<I"))
        cases.append(("missing rule entry", RULE_ARRAY, 0, None))
        cases.append(("oversized guid count", RULE_GUIDS - 4, 4097, "<I"))
        for name, address, value, fmt in cases:
            with self.subTest(case=name):
                self.restriction_db(OTHER_ASSET)
                if fmt:
                    self.put(address, value, fmt)
                else:
                    self.put(address, value)
                self.assertEqual(self.call(self.hooks[TARGETS[0]], ASSET), 1)
        with self.subTest(case="missing listed asset"):
            self.restriction_db(0)
            self.assertEqual(self.call(self.hooks[TARGETS[0]], ASSET), 1)

    def test_uncovered_weapon_roster_keeps_native_selection(self):
        self.equipment(0x144D77620, 0x144F41FC0, 0x38, 4131)
        self.typed(OTHER_ASSET, 0x144F41FC0)
        self.restriction_db(OTHER_ASSET)
        self.rule = 1
        self.assertEqual(self.roster(), 1)
        self.assertFalse(self.writes)

    def test_infantry_deployment_preserves_disabled_for_native_rejection(self):
        args = (1, 2, 3, 4, 1, 1)
        self.assertEqual(self.call(self.hooks[TARGETS[1]], *args, caller=0x140B81A85), 0x987654321)
        self.assertEqual(self.forwarded, [[1, 2, 3, 4, 1, 0]])

    def test_all_infantry_network_loadout_syncs_preserve_disabled(self):
        for caller in SYNC_CALLERS:
            for flag in (0, 1):
                self.call(self.hooks[TARGETS[1]], 1, 2, 3, 4, 0, flag, caller=caller)
                self.assertEqual(self.forwarded[-1], [1, 2, 3, 4, 0, 0])

    def test_each_network_callsite_is_guarded(self):
        for address, prefix in zip(TARGETS, PREFIXES):
            self.code(address, bytes.fromhex(prefix))
        for caller in SYNC_CALLERS[1:]:
            with self.subTest(caller=hex(caller)):
                original = bytes(self.cpu.mem_read(caller - 5, 5))
                self.code(caller - 5, b"\x90" * 5)
                self.cpu.ctl_remove_cache(self.install, self.install + 4096)
                self.registrations.clear()
                self.call(self.install, 1, 2)
                self.assertEqual(self.registrations, [(1, 2)])
                self.code(caller - 5, original)

    def test_infantry_preview_preserves_flags(self):
        for flag in (0, 1):
            self.call(self.hooks[TARGETS[1]], 1, 2, 3, 4, 0, flag)
            self.assertEqual(self.forwarded[-1], [1, 2, 3, 4, 0, flag])

    def test_vehicle_deployment_and_passenger_flag(self):
        self.assertEqual(self.call(self.hooks[TARGETS[2]], 1, 2, 3, 4, 5, 1, 0, caller=0x140B81E99), 0x987654321)
        self.assertEqual(self.forwarded, [[1, 2, 3, 4, 5, 1, 1]])
        self.call(self.hooks[TARGETS[1]], 1, 2, 4, 5, 1, 1, caller=0x140AA4FD7)
        self.assertEqual(self.forwarded[-1], [1, 2, 4, 5, 1, 1])

    def test_vehicle_preview_preserves_flags(self):
        for flag in (0, 1):
            self.call(self.hooks[TARGETS[2]], 1, 2, 3, 4, 5, 0, flag)
            self.assertEqual(self.forwarded[-1], [1, 2, 3, 4, 5, 0, flag])

    def test_forbidden_weapon_instance_selection(self):
        self.equipment(0x144D77620, 0x144F41FC0, 0x38, 4131)
        self.rule = 1
        self.assertEqual(self.roster(), 0)
        self.assertEqual(self.writes, [(ENTITY + 0xD8, 1), (ENTITY + 0xB0, 0)])
        self.assertEqual(self.get(VALID_VALUE, "<B"), 1)
        self.assertEqual(self.get(RULE_VALUE, "<B"), 1)

    def test_forbidden_gadget_selection(self):
        self.equipment(0x144D77620, 0x144F41FC0, 0x38, 4132)
        self.rule = 2
        self.assertEqual(self.roster(), 0)

    def test_allowed_weapon_keeps_native_selection(self):
        self.equipment(0x144D77620, 0x144F41FC0, 0x38)
        self.assertEqual(self.roster(), 1)
        self.assertFalse(self.writes)

    def test_native_nonselectable_stays_nonselectable(self):
        self.equipment(0x144D77620, 0x144F41FC0, 0x38)
        self.native_selectable = 0
        self.assertEqual(self.roster(), 0)
        self.assertFalse(self.writes)

    def test_wrong_asset_type_is_untouched(self):
        self.equipment(0x144D77620, 0x144D549E0, 0x38)
        self.rule = 1
        self.assertEqual(self.roster(), 1)

    def test_empty_guid_avoids_lookup(self):
        self.typed(ITEM, 0x144D77620)
        self.assertEqual(self.roster(), 1)
        self.assertFalse(self.lookups)

    def test_missing_asset_is_untouched(self):
        self.equipment(0x144D77620, 0x144F41FC0, 0x38)
        self.assets.clear()
        self.assertEqual(self.roster(), 1)

    def test_null_item_is_untouched(self):
        self.put(ENTITY + 0x90, 0)
        self.assertEqual(self.roster(), 1)

    def test_missing_registry_is_untouched(self):
        self.typed(ITEM, 0x144D77620)
        self.put(ITEM + 0x38, 1)
        self.put(0x144765048, 0)
        self.assertEqual(self.roster(), 1)

    def test_all_six_kit_indices(self):
        self.equipment(0x144D77CA0, 0x144D54B60, 0x38)
        self.put(ASSET + 0x78, 0x10C000)
        for index, name in enumerate(("assault", "medic", "support", "scout", "tanker", "pilot")):
            self.cpu.mem_write(0x10C000, name.encode() + b"\0")
            self.put(SYNCED + 0x110 + index, 0, "<B")
            self.assertEqual(self.roster(), 0, name)
            self.put(SYNCED + 0x110 + index, 1, "<B")
            self.native_calls = 0
            self.assertEqual(self.roster(), 1, name)
            self.native_calls = 0

    def test_unknown_kit_is_untouched(self):
        self.equipment(0x144D77CA0, 0x144D54B60, 0x38)
        self.put(ASSET + 0x78, 0x10C000)
        self.cpu.mem_write(0x10C000, b"other\0")
        self.cpu.mem_write(SYNCED, b"\0" * 0x200)
        self.assertEqual(self.roster(), 1)

    def test_land_air_vehicle_selection_and_restore(self):
        self.equipment(0x144D77120, 0x144D549E0, 0x28, 4136)
        for category in (0, 1):
            self.put(ASSET + 0x30, category, "<I")
            self.put(SYNCED + 0xE6 + category, 0, "<B")
            self.assertEqual(self.roster(), 0)
            self.native_calls = 0
            self.put(SYNCED + 0xE6 + category, 1, "<B")
            self.assertEqual(self.roster(), 1)
            self.native_calls = 0

    def test_unknown_vehicle_category_keeps_native_result(self):
        self.equipment(0x144D77120, 0x144D549E0, 0x28)
        self.put(ASSET + 0x30, 3, "<I")
        self.cpu.mem_write(SYNCED, b"\0" * 0x200)
        self.assertEqual(self.roster(), 1)

    def test_no_settings_does_not_disable_kit(self):
        self.equipment(0x144D77CA0, 0x144D54B60, 0x38)
        self.put(0x14464C1F0, 0)
        self.assertEqual(self.roster(), 1)

    def test_missing_selection_output_still_publishes_rule_lock(self):
        self.equipment(0x144D77620, 0x144F41FC0, 0x38)
        self.rule = 1
        self.put(ENTITY + 0xB0, 0)
        self.assertEqual(self.roster(), 1)
        self.assertEqual(self.writes, [(ENTITY + 0xD8, 1)])
        self.assertEqual(self.get(VALID_VALUE, "<B"), 1)
        self.assertEqual(self.get(RULE_VALUE, "<B"), 1)

    def test_plain_unlock_and_weapon_unlock_use_base_range(self):
        for class_id in (432, 439, 446, 449, 450):
            self.equipment(0x144D77620, 0x144E86660, 0x38)
            self.typed(ASSET, 0x144E86660, class_id)
            self.rule = 1
            self.native_calls = 0
            self.assertEqual(self.roster(), 0)

    def test_equipped_forbidden_item_publishes_rule_lock_without_hiding(self):
        self.equipment(0x144D77620, 0x144F41FC0, 0x38)
        self.rule, self.native_selectable = 1, 0
        self.native_equipped = 1
        self.assertEqual(self.roster(), 0)
        self.assertEqual(self.get(VALID_VALUE, "<B"), 1)
        self.assertEqual(self.get(RULE_VALUE, "<B"), 1)
        self.assertEqual(self.get(EQUIPPED_VALUE, "<B"), 1)

    def test_other_lock_and_purchase_outputs_remain_unchanged(self):
        self.equipment(0x144D77620, 0x144F41FC0, 0x38)
        self.rule = 1
        values = []
        for i, offset in enumerate((0xC0, 0xC8, 0xD0, 0xE0, 0xE8, 0xF0)):
            prop, value = 0x116000 + i * 0x80, 0x117000 + i * 8
            self.put(ENTITY + offset, prop)
            self.put(prop + 0x38, value)
            self.put(value, 0x51 + i, "<B")
            values.append((value, 0x51 + i))
        self.assertEqual(self.roster(), 0)
        for address, expected in values:
            self.assertEqual(self.get(address, "<B"), expected)
        self.assertEqual(self.writes, [(ENTITY + 0xD8, 1), (ENTITY + 0xB0, 0)])

    def test_native_unavailable_item_stays_unavailable(self):
        self.equipment(0x144D77620, 0x144F41FC0, 0x38)
        self.rule, self.native_valid = 1, 0
        self.assertEqual(self.roster(), 0)
        self.assertEqual(self.get(VALID_VALUE, "<B"), 0)
        self.assertEqual(self.get(RULE_VALUE, "<B"), 1)

    def test_missing_rule_output_still_prevents_selection(self):
        self.equipment(0x144D77620, 0x144F41FC0, 0x38)
        self.rule = 1
        self.put(ENTITY + 0xD8, 0)
        self.assertEqual(self.roster(), 0)
        self.assertEqual(self.writes, [(ENTITY + 0xB0, 0)])

    def test_native_rule_lock_is_preserved_for_other_reasons(self):
        self.equipment(0x144D77620, 0x144F41FC0, 0x38)
        self.native_rule_locked, self.native_selectable = 1, 0
        self.assertEqual(self.roster(), 0)
        self.assertEqual(self.get(RULE_VALUE, "<B"), 1)
        self.assertFalse(self.writes)

    def test_reenabled_item_restores_native_validity(self):
        self.equipment(0x144D77620, 0x144F41FC0, 0x38)
        self.rule = 1
        self.roster()
        self.rule, self.native_calls = 0, 0
        self.assertEqual(self.roster(), 1)
        self.assertEqual(self.get(VALID_VALUE, "<B"), 1)
        self.assertEqual(self.get(RULE_VALUE, "<B"), 0)

    def weapon_class(self):
        self.typed(ITEM, 0x144D776A0)
        self.put(ITEM + 0x28, 0x1111)
        self.assets[0x1111] = 0x10F000
        self.put(0x144669308, 0x110000)
        self.put(0x110020, 0x110100)
        self.put(0x110120, 0x110208)
        self.put(0x110204, 1, "<I")
        self.put(0x110208, 0x110300)
        self.put(0x110328, 0x110408)
        self.put(0x110404, 1, "<I")
        self.put(0x110408, 0x2222)
        self.assets[0x2222] = ASSET
        self.typed(ASSET, 0x144F41FC0)
        self.put(ASSET + 0xE0, 0x10F000)

    def test_bare_weapon_class_resolves_concrete_unlock(self):
        self.weapon_class()
        self.rule = 1
        self.assertEqual(self.roster(), 0)
        self.assertIn(ITEM + 0x28, self.lookups)
        self.assertNotIn(ITEM + 0x38, self.lookups)

    def test_allowed_weapon_class_stays_available(self):
        self.weapon_class()
        self.assertEqual(self.roster(), 1)

    def test_mixed_weapon_class_keeps_allowed_variant_available(self):
        self.weapon_class()
        self.rule = 1
        self.put(0x110404, 2, "<I")
        self.put(0x110418, 0x3333)
        self.assets[0x3333] = 0x111000
        self.typed(0x111000, 0x144F41FC0)
        self.put(0x111000 + 0xE0, 0x10F000)
        self.asset_rules[0x111000] = 0
        self.assertEqual(self.roster(), 1)

    def test_unrelated_weapon_class_is_untouched(self):
        self.weapon_class()
        self.rule = 1
        self.put(ASSET + 0xE0, 0x10F100)
        self.assertEqual(self.roster(), 1)

    def test_bare_class_without_database_is_untouched(self):
        self.weapon_class()
        self.rule = 1
        self.put(0x144669308, 0)
        self.assertEqual(self.roster(), 1)

    def test_class_database_array_limits(self):
        self.weapon_class()
        self.rule = 1
        self.put(0x110404, 4097, "<I")
        self.assertEqual(self.roster(), 1)

    def test_incomplete_class_database_keeps_native_state(self):
        self.weapon_class()
        self.rule = 1
        self.put(0x110404, 2, "<I")
        self.put(0x110418, 0x9999)
        self.assertEqual(self.roster(), 1)

    def test_missing_class_rule_keeps_native_state(self):
        self.weapon_class()
        self.rule = 1
        self.put(0x110204, 2, "<I")
        self.put(0x110210, 0)
        self.assertEqual(self.roster(), 1)

    def test_reenabled_weapon_restores_native_selection(self):
        self.equipment(0x144D77620, 0x144F41FC0, 0x38)
        self.rule = 1
        self.assertEqual(self.roster(), 0)
        self.rule, self.native_calls = 0, 0
        self.assertEqual(self.roster(), 1)

    def test_other_disabled_kit_does_not_disable_assault(self):
        self.equipment(0x144D77CA0, 0x144D54B60, 0x38)
        self.put(ASSET + 0x78, 0x10C000)
        self.cpu.mem_write(0x10C000, b"assault\0")
        self.cpu.mem_write(SYNCED + 0x111, b"\0" * 5)
        self.assertEqual(self.roster(), 1)

    def test_game_info_enables_only_the_native_presentation_input(self):
        self.native_info = bytes([0]) + bytes(range(1, 32))
        before_root = bytes(self.cpu.mem_read(ROOT, 0x100))
        self.call(self.hooks[TARGETS[4]], 0x1234, INFO, caller=GAME_INFO_CALLER)
        self.assertEqual(bytes(self.cpu.mem_read(INFO, 32)), b"\x01" + self.native_info[1:])
        self.assertEqual(bytes(self.cpu.mem_read(ROOT, 0x100)), before_root)
        self.assertEqual(self.info_calls, 1)
        self.assertEqual(self.mod_file_opens, 1)
        self.assertFalse(self.writes, "native update owns publication")

    def test_game_info_disables_rule_gate_only_for_launcher_mod_sessions(self):
        self.native_info = bytes([1]) + bytes(range(1, 32))
        self.mods_active = True
        self.call(self.hooks[TARGETS[4]], 0x1234, INFO, caller=GAME_INFO_CALLER)
        self.assertEqual(self.get(INFO, "<B"), 0)
        self.assertEqual(self.mod_file_opens, 1)
        self.call(self.hooks[TARGETS[4]], 0x1234, INFO, caller=GAME_INFO_CALLER)
        self.assertEqual(self.get(INFO, "<B"), 0)
        self.assertEqual(self.mod_file_opens, 1, "the launcher marker is checked once")
        self.put(ROOT + 0x90, 17, "<I")
        self.call(self.hooks[TARGETS[4]], 0x1234, INFO, caller=GAME_INFO_CALLER)
        self.assertEqual(self.get(INFO, "<B"), 1, "inactive sessions keep native output")

    def test_game_info_session_state_boundaries(self):
        for state in (*range(19), 0x7FFFFFFF, 0x80000000, 0xFFFFFFFF):
            with self.subTest(state=state):
                self.put(ROOT + 0x90, state, "<I")
                self.call(self.hooks[TARGETS[4]], 1, INFO, caller=GAME_INFO_CALLER)
                self.assertEqual(self.get(INFO, "<B"), int(4 <= state < 17))

    def test_game_info_missing_runtime_or_session_preserves_native_input(self):
        for address, value in ((ROOT_GLOBAL, ROOT), (ROOT + 0x58, SESSION)):
            with self.subTest(address=hex(address)):
                self.put(address, 0)
                self.call(self.hooks[TARGETS[4]], 1, INFO, caller=GAME_INFO_CALLER)
                self.assertEqual(self.get(INFO, "<B"), 0)
                self.put(address, value)

    def test_game_info_other_callers_and_native_true_are_preserved(self):
        for caller in (STOP, GAME_INFO_CALLER + 1):
            self.call(self.hooks[TARGETS[4]], 1, INFO, caller=caller)
            self.assertEqual(self.get(INFO, "<B"), 0)
        self.native_info = bytes([1]) + bytes(31)
        self.put(ROOT + 0x90, 17, "<I")
        self.call(self.hooks[TARGETS[4]], 1, INFO, caller=GAME_INFO_CALLER)
        self.assertEqual(self.get(INFO, "<B"), 1)

    def test_game_info_ending_session_restores_native_input(self):
        self.call(self.hooks[TARGETS[4]], 1, INFO, caller=GAME_INFO_CALLER)
        self.assertEqual(self.get(INFO, "<B"), 1)
        self.put(ROOT + 0x58, 0)
        self.call(self.hooks[TARGETS[4]], 1, INFO, caller=GAME_INFO_CALLER)
        self.assertEqual(self.get(INFO, "<B"), 0)

    def test_game_info_null_output_and_recursive_original_are_safe(self):
        self.call(self.hooks[TARGETS[4]], 1, 0, caller=GAME_INFO_CALLER)
        self.assertEqual(self.info_calls, 1)
        self.originals[self.hooks[TARGETS[4]]] = self.hooks[TARGETS[4]]
        self.call(self.hooks[TARGETS[4]], 1, INFO, caller=GAME_INFO_CALLER)
        self.assertEqual(self.info_calls, 1)

    def test_missing_originals_do_not_recurse(self):
        self.originals.clear()
        self.assertEqual(self.call(self.hooks[TARGETS[0]], ASSET), 1)
        self.assertEqual(self.call(self.hooks[TARGETS[1]], 1, 2, 3, 4, 0, 0), 0)
        self.assertEqual(self.call(self.hooks[TARGETS[2]], 1, 2, 3, 4, 5, 0, 0), 0)
        self.call(self.hooks[TARGETS[3]], ENTITY)
        self.call(self.hooks[TARGETS[4]], 1, INFO, caller=GAME_INFO_CALLER)
        self.assertEqual(self.native_calls, 0)
        self.assertEqual(self.info_calls, 0)
        self.assertFalse(self.writes)


class CoffSectionTests(unittest.TestCase):
    def parse_section(self, long_name):
        name = b".rdata$.refptr.example" if long_name else b".text"
        payload = b"\x90\x90\x90\xc3"
        strings = struct.pack("<I", 4 + len(name) + 1) + name + b"\0"
        header = struct.pack("<HHIIIHH", 0x8664, 1, 0, 64, 0, 0, 0)
        section = struct.pack("<8sIIIIIIHHI", b"/4" if long_name else name,
                              0, 0, 4, 60, 0, 0, 0, 0, 0)
        with tempfile.TemporaryDirectory(prefix="tonga-coff-test-") as folder:
            path = Path(folder) / "fixture.o"
            path.write_bytes(header + section + payload + strings)
            parsed = Coff(path).sections[1]
        self.assertEqual(parsed["name"], name.decode())
        self.assertEqual(parsed["data"], payload)
        self.assertEqual(parsed["relocations"], [])

    def test_short_section_name(self):
        self.parse_section(False)

    def test_long_section_name(self):
        self.parse_section(True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--runtime", type=Path, default=RUNTIME)
    args, remaining = parser.parse_known_args()
    RUNTIME = args.runtime
    unittest.main(argv=[__file__, *remaining], verbosity=2)
