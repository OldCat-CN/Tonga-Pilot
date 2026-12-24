"""Optional offline tests using a separately supplied, verified BFV snapshot.

No game process, game file writing, control connection or network is involved.
The snapshot is not distributed. Native provider/allocator boundaries use
synthetic inventory. Restriction decisions and builders execute BFV code.
"""
import argparse
import hashlib
import struct
import unittest
from pathlib import Path

from unicorn import UC_HOOK_CODE
from unicorn.x86_const import UC_X86_REG_RAX, UC_X86_REG_RCX, UC_X86_REG_RDX, UC_X86_REG_R8

import test_restrictions_runtime as payload
from build_lan_runtime import PE

SNAPSHOT_SHA256 = "B4A6DF1EDED0CF5B4C0AECBABDC69586FC916919C470251C41E08C404593BAE8"
GAME_BASE = 0x140000000
GAME = None
GAME_PE = None
P, V, L, C, OUT, MODELS, ASSETS = 0x200000, 0x201000, 0x202000, 0x203000, 0x204000, 0x210000, 0x220000
VEHICLE, VC, VL, WRAP, ARRAY = 0x230000, 0x231000, 0x232000, 0x233000, 0x234008
PROVIDER_LOADOUT, PROVIDER_MODEL, PROVIDER_VEHICLE = 0x100200, 0x100210, 0x100220
RULE_OBJECT, RULE_ASSET, RULE_ARRAY, RULE, GUID_ARRAY, EMPTY = (
    0x240000, 0x241000, 0x242008, 0x243000, 0x244008, 0x245008)
EXTRAS, TRAMPOLINE = 0x246000, 0x260000


def native_bytes(address, size):
    offset = GAME_PE.rva_to_offset(address - GAME_BASE)
    return GAME[offset:offset + size]


class NativeTests(unittest.TestCase):
    def setUp(self):
        self.h = h = payload.RestrictionTests()
        h.setUpClass()
        h.setUp()
        h.map(P, 0x70000)
        self.appended, self.extra_local, self.extra_network = [], [], []
        # Load the native builders and the actual restriction/category logic.
        for address, size in ((0x140AA4CF0, 0x26B), (0x140AA4F60, 0x200),
                              (0x1409E71C0, 0x299), (0x1409E8280, 0x548)):
            h.code(address, native_bytes(address, size))
        for target in payload.TARGETS[1:3]:
            h.originals[h.hooks[target]] = target
        # The first ten bytes contain complete instructions, with no RIP data.
        h.code(TRAMPOLINE, native_bytes(0x1409E71C0, 10) + b"\x48\xb8" +
               struct.pack("<Q", 0x1409E71CA) + b"\xff\xe0")
        h.originals[h.hooks[payload.TARGETS[0]]] = TRAMPOLINE
        h.code(payload.TARGETS[0], b"\xe9" + struct.pack("<i", h.hooks[payload.TARGETS[0]] - payload.TARGETS[0] - 5))
        h.put(P, V)
        for offset, stub in ((0x58, PROVIDER_LOADOUT), (0xF0, PROVIDER_MODEL), (0x160, PROVIDER_VEHICLE)):
            h.put(V + offset, stub)
        h.put(0x144391358, 0)
        h.map(0x1446D2140, 16)
        self.model_by_guid = {}
        for i in range(6):
            model, asset = MODELS + i * 0x200, ASSETS + i * 0x200
            h.put(L + 0x50 + i * 16, 100 + i)
            h.put(model + 0x10, 200 + i)
            h.typed(asset, 0x144F41FC0)
            h.put(asset - 0x10, 200 + i)
            h.put(asset + 0x14, 0x100, "<H")
            h.assets[200 + i] = asset
            self.model_by_guid[100 + i] = model
        # A real native restriction database with a melee category rule.
        h.put(0x144669308, RULE_OBJECT)
        h.put(RULE_OBJECT + 0x20, RULE_ASSET)
        h.put(RULE_ASSET + 0x20, RULE_ARRAY)
        h.put(RULE_ARRAY - 4, 1, "<I")
        h.put(RULE_ARRAY, RULE)
        h.put(RULE + 0x18, 1, "<I")
        h.put(RULE + 0x20, EMPTY)
        h.put(RULE + 0x28, GUID_ARRAY)
        h.put(RULE + 0x30, EMPTY)
        h.put(GUID_ARRAY - 4, 1, "<I")
        h.put(GUID_ARRAY, 200)
        h.put(payload.SYNCED + 0xE9, 0, "<B")
        self.extra_count = 0
        self.boundaries = (PROVIDER_LOADOUT, PROVIDER_MODEL, PROVIDER_VEHICLE,
            0x140AAACC0, 0x140F3E600, 0x140AA87D0, 0x140ABAA00, 0x1423E18B0,
            0x140AAF410, 0x140AAABC0, 0x1434AD690, 0x140590570, 0x1431C76C0,
            0x1409F3E00, 0x1434AD4F0, 0x140ABB7A0, 0x1431C7540,
            0x140A9D830, 0x140593550, 0x141365820)
        for address in self.boundaries:
            h.code(address)
            h.cpu.hook_add(UC_HOOK_CODE, self.native_boundary, begin=address, end=address)

    def native_boundary(self, cpu, address, size, data):
        h = self.h
        rcx, rdx = cpu.reg_read(UC_X86_REG_RCX), cpu.reg_read(UC_X86_REG_RDX)
        result = 0
        if address == PROVIDER_LOADOUT:
            result = L
        elif address == PROVIDER_MODEL:
            result = self.model_by_guid.get(h.get(rdx), 0)
        elif address == PROVIDER_VEHICLE:
            result = VEHICLE
        elif address == 0x140AAACC0:
            result = C
        elif address == 0x140F3E600:
            result = rcx
        elif address == 0x140AA87D0:
            h.put(rdx, EXTRAS if self.extra_count else 0)
            h.put(rdx + 8, EXTRAS + self.extra_count * 16 if self.extra_count else 0)
            h.put(rdx + 16, EXTRAS + self.extra_count * 16 if self.extra_count else 0)
            h.put(rdx + 24, 0)
        elif address == 0x140ABAA00:
            self.appended.append(cpu.reg_read(UC_X86_REG_R8))
        elif address == 0x140AAF410:
            result = VC
        elif address == 0x140AAABC0:
            result = VL
        elif address == 0x140590570:
            h.put(rcx, rdx)
            result = rcx
        elif address in (0x1409F3E00, 0x140ABB7A0):
            result = OUT
        elif address == 0x1434AD4F0:
            self.extra_network.append(h.get(rdx + 8))
        elif address == 0x1431C7540:
            self.extra_local.append(h.get(rdx + 8))
        cpu.reg_write(UC_X86_REG_RAX, result)

    def test_real_type_records_match_payload_fixture(self):
        for type_address, expected in payload.TYPES.items():
            self.assertEqual(struct.unpack("<HH", native_bytes(type_address + 0x48, 4)), expected)

    def test_native_entry_and_callsite_guards_match_snapshot(self):
        for address, prefix in zip(payload.TARGETS, payload.PREFIXES):
            self.assertEqual(native_bytes(address, 8), bytes.fromhex(prefix))
        callers = [(0x140AA4DEB, 0x1409E71C0), (0x140AA4E70, 0x1409E71C0),
                   (0x140AA50D4, 0x1409E71C0), (0x140B81E99, 0x140AA4F60)]
        callers.extend((caller, 0x140AA4CF0) for caller in payload.SYNC_CALLERS)
        for caller, target in callers:
            code = native_bytes(caller - 5, 5)
            self.assertEqual(code[0], 0xE8)
            self.assertEqual(caller + struct.unpack_from("<i", code, 1)[0], target)

    def test_native_restriction_preserves_server_rejection(self):
        h = self.h
        self.assertEqual(h.call(h.hooks[payload.TARGETS[0]], ASSETS), 1)
        self.assertEqual(h.call(h.hooks[payload.TARGETS[0]], ASSETS, caller=0x140AA4DEB), 2)
        h.put(payload.SYNCED + 0xE9, 1, "<B")
        self.assertEqual(h.call(h.hooks[payload.TARGETS[0]], ASSETS), 0)

    def test_all_native_network_builders_filter_melee(self):
        h = self.h
        for caller in payload.SYNC_CALLERS:
            self.appended.clear()
            h.call(h.hooks[payload.TARGETS[1]], P, 0, OUT, C, 1, 0, caller=caller)
            self.assertEqual(self.appended, [ASSETS + i * 0x200 for i in range(1, 6)])

    def test_native_categories_use_independent_settings(self):
        h = self.h
        for category in range(1, 25):
            with self.subTest(category=category):
                h.cpu.mem_write(payload.SYNCED, b"\x01" * 0x200)
                h.put(RULE + 0x18, category, "<I")
                self.assertEqual(h.call(h.hooks[payload.TARGETS[0]], ASSETS), 0)
                h.put(payload.SYNCED + 0xE8 + category, 0, "<B")
                self.assertEqual(h.call(h.hooks[payload.TARGETS[0]], ASSETS), 1)
                self.assertEqual(h.get(payload.SYNCED + 0xE6, "<B"), 1)
                self.assertEqual(h.get(payload.SYNCED + 0xE7, "<B"), 1)
                self.appended.clear()
                h.call(h.hooks[payload.TARGETS[1]], P, 0, OUT, C, 1, 0, caller=payload.SYNC_CALLERS[0])
                self.assertEqual(self.appended, [ASSETS + i * 0x200 for i in range(1, 6)])

    def test_roster_uses_native_weapon_and_gadget_restrictions(self):
        h = self.h
        h.typed(payload.ITEM, 0x144D77620)
        h.put(payload.ITEM + 0x38, 200)
        for class_id in (439, 446, 449, 450):
            with self.subTest(class_id=class_id):
                h.typed(ASSETS, 0x144E86660, class_id)
                h.put(payload.SYNCED + 0xE9, 0, "<B")
                h.native_calls = 0
                self.assertEqual(h.roster(), 0)
                self.assertEqual(h.get(payload.VALID_VALUE, "<B"), 0)
                h.put(payload.SYNCED + 0xE9, 1, "<B")
                h.native_calls = 0
                self.assertEqual(h.roster(), 1)
                self.assertEqual(h.get(payload.VALID_VALUE, "<B"), 1)

    def test_preview_and_restored_rules_keep_equipment(self):
        h = self.h
        h.call(h.hooks[payload.TARGETS[1]], P, 0, OUT, C, 1, 0)
        self.assertEqual(len(self.appended), 6)
        self.appended.clear()
        h.put(payload.SYNCED + 0xE9, 1, "<B")
        h.call(h.hooks[payload.TARGETS[1]], P, 0, OUT, C, 1, 0, caller=payload.SYNC_CALLERS[0])
        self.assertEqual(len(self.appended), 6)

    def test_extra_loadout_melee_removed_from_both_outputs(self):
        h = self.h
        self.extra_count = 2
        for i in range(2):
            h.put(EXTRAS + i * 16, 7 + i, "<I")
            h.put(EXTRAS + i * 16 + 8, ASSETS + i * 0x200)
        h.call(h.hooks[payload.TARGETS[1]], P, 0, OUT, C, 1, 0, caller=payload.SYNC_CALLERS[1])
        self.assertEqual(self.extra_network, [ASSETS + 0x200])
        self.assertEqual(self.extra_local, self.extra_network)

    def test_native_passenger_fallback_removes_infantry_melee(self):
        h = self.h
        h.put(VC + 0xA8, 0, "<B")
        h.call(h.hooks[payload.TARGETS[2]], P, 0, 1, OUT, C, 1, 0, caller=0x140B81E99)
        self.assertEqual(self.appended, [ASSETS + i * 0x200 for i in range(1, 6)])

    def test_native_driver_keeps_allowed_vehicle_equipment(self):
        h = self.h
        h.put(VC + 0xA8, 1, "<B")
        h.put(VL + 0x58, WRAP)
        h.put(WRAP + 0x18, ARRAY)
        h.put(ARRAY - 4, 13, "<I")
        for i in range(3):
            slot, vector = 0x235000 + i * 0x100, 0x236008 + i * 0x100
            h.put(ARRAY + i * 8, slot)
            h.put(slot + 0x28, vector)
            h.put(vector - 4, 1, "<I")
            h.put(vector, ASSETS + i * 0x200)
        h.call(h.hooks[payload.TARGETS[2]], P, 0, 1, OUT, C, 1, 0, caller=0x140B81E99)
        self.assertEqual(self.appended, [ASSETS + 0x200, ASSETS + 0x400])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--game-snapshot", type=Path, required=True)
    parser.add_argument("--runtime", type=Path, default=payload.RUNTIME)
    args, remaining = parser.parse_known_args()
    GAME = args.game_snapshot.read_bytes()
    if hashlib.sha256(GAME).hexdigest().upper() != SNAPSHOT_SHA256:
        parser.error("Expected the verified BFV 3635338 offline snapshot")
    GAME_PE = PE(GAME)
    payload.RUNTIME = args.runtime
    unittest.main(argv=[__file__, *remaining], verbosity=2)
