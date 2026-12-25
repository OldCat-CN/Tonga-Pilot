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
from unicorn.x86_const import (UC_X86_REG_RAX, UC_X86_REG_RCX, UC_X86_REG_RDX,
                               UC_X86_REG_R8, UC_X86_REG_R9, UC_X86_REG_RSP)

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
        for address, expected in payload.RULE_LAYOUT.items():
            self.assertEqual(struct.unpack("<I", native_bytes(address, 4))[0], expected)
        for address, expected in payload.BYTE_LAYOUT.items():
            self.assertEqual(native_bytes(address, 1), bytes([expected]))
        for address, expected in payload.EXTRA_PREFIXES.items():
            self.assertEqual(native_bytes(address, 8), bytes.fromhex(expected))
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

    def test_all_native_infantry_network_builders_keep_melee_for_rejection(self):
        h = self.h
        for caller in payload.SYNC_CALLERS:
            self.appended.clear()
            h.call(h.hooks[payload.TARGETS[1]], P, 0, OUT, C, 1, 0, caller=caller)
            self.assertEqual(self.appended, [ASSETS + i * 0x200 for i in range(6)])

    def test_native_server_validator_rejects_infantry_and_accepts_filtered_passenger(self):
        h = self.h
        validator, wrapper = 0x140849B20, 0x1409E7B20
        component, request, entries, slots = 0x290000, 0x292000, 0x293008, 0x294000
        h.map(component, 0x6000)
        h.code(validator, native_bytes(validator, 0x1DD))
        h.code(wrapper, native_bytes(wrapper, 0x13))
        h.put(0x144208000, 0, "<I")
        h.put(component + 0x1D8, slots)
        h.put(request, entries)
        for boundary in (0x1417D9800, 0x1417DA600, 0x14196CBE0):
            h.code(boundary)
        h.code(0x1417DA600, b"\xb0\x01\xc3")  # Synthetic ownership allows every test item.
        for vehicle, expected_rejection in ((False, 1), (True, 0)):
            with self.subTest(vehicle=vehicle):
                self.appended.clear()
                if vehicle:
                    h.put(VC + 0xA8, 0, "<B")
                    h.call(h.hooks[payload.TARGETS[2]], P, 0, 1, OUT, C, 1, 0, caller=0x140B81E99)
                else:
                    h.call(h.hooks[payload.TARGETS[1]], P, 0, OUT, C, 1, 0, caller=payload.SYNC_CALLERS[0])
                h.put(entries - 4, len(self.appended), "<I")
                for index, asset in enumerate(self.appended):
                    h.put(entries + index * 0x28, index, "<I")
                    h.put(entries + index * 0x28 + 8, asset)
                    h.put(entries + index * 0x28 + 0x10, EMPTY)
                h.call(validator, component, request)
                self.assertEqual(h.get(component + 0xAEC, "<B"), expected_rejection)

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
                self.assertEqual(self.appended, [ASSETS + i * 0x200 for i in range(6)])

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
                self.assertEqual(h.get(payload.VALID_VALUE, "<B"), 1)
                self.assertEqual(h.get(payload.RULE_VALUE, "<B"), 1)
                h.put(payload.SYNCED + 0xE9, 1, "<B")
                h.native_calls = 0
                self.assertEqual(h.roster(), 1)
                self.assertEqual(h.get(payload.VALID_VALUE, "<B"), 1)
                self.assertEqual(h.get(payload.RULE_VALUE, "<B"), 0)

    def test_native_constructor_registers_locked_by_rules_at_d8(self):
        h = self.h
        constructor, stop = 0x140CA6970, 0x140CA6BCE
        h.code(constructor, native_bytes(constructor, stop - constructor))
        base_ctor, register_property = 0x141BA2070, 0x141B97C20
        h.code(base_ctor)
        h.code(register_property)
        registered = {}

        def register(cpu, address, size, data):
            key = cpu.reg_read(UC_X86_REG_R9)
            output = cpu.reg_read(UC_X86_REG_RDX)
            prop = 0x270000 + len(registered) * 0x80
            registered[key] = prop
            h.put(output, prop)

        h.cpu.hook_add(UC_HOOK_CODE, register, begin=register_property, end=register_property)
        h.put(payload.STACK, payload.STOP)
        for reg, value in ((UC_X86_REG_RCX, payload.ENTITY),
                           (UC_X86_REG_RDX, 0x274000), (UC_X86_REG_R8, 0x275000),
                           (UC_X86_REG_R9, 0x276000), (UC_X86_REG_RSP, payload.STACK)):
            h.map(value, 0x100)
            h.cpu.reg_write(reg, value)
        h.cpu.emu_start(constructor, stop, count=2000)
        # The property identifier and destination come from native code.
        self.assertEqual(h.get(payload.ENTITY + 0xD8), registered[0xEAE28789])
        self.assertEqual(h.get(payload.ENTITY + 0xB8), registered[0x584ED3CC])
        self.assertNotEqual(h.get(payload.ENTITY + 0xA8), registered[0xEAE28789])

    def test_native_game_info_constructor_separates_presentation_and_admin(self):
        h = self.h
        h.map(0x270000, 0x20000)
        constructor = 0x140B29400
        h.code(constructor, native_bytes(constructor, 0x1BD))
        registered = {}
        for address in (0x141BA2070, 0x141B97C20, 0x141B97CF0,
                        0x1405A1E40, 0x1432A7460, 0x1405A2590):
            h.code(address)

        def boundary(cpu, address, size, data):
            if address in (0x1405A1E40, 0x1432A7460):
                cpu.reg_write(UC_X86_REG_RAX, 0x280000)
            elif address in (0x141B97C20, 0x141B97CF0):
                key = cpu.reg_read(UC_X86_REG_R9)
                prop = 0x270000 + len(registered) * 0x80
                registered[key] = prop
                h.put(cpu.reg_read(UC_X86_REG_RDX), prop)

        for address in (0x141B97C20, 0x141B97CF0, 0x1405A1E40, 0x1432A7460):
            h.cpu.hook_add(UC_HOOK_CODE, boundary, begin=address, end=address)
        h.call(constructor, payload.ENTITY, 0x274000, 0x275000, 0x276000)
        self.assertEqual(h.get(payload.ENTITY + 0x38), registered[0x27952D4A])
        self.assertEqual(h.get(payload.ENTITY + 0x50), registered[0xA4B9A850])
        self.assertNotEqual(registered[0x27952D4A], registered[0xA4B9A850])

    def prepare_native_game_info_update(self):
        h = self.h
        h.map(0x280000, 0x6000)
        update, provider, vtable, info_obj, manager = (
            0x140B2F140, 0x280000, 0x281000, 0x282000, 0x283000)
        h.code(update, native_bytes(update, 0x280))
        h.put(payload.ENTITY + 0x18, 8, "<I")
        h.put(payload.ENTITY + 0x30, provider)
        h.put(provider, vtable)
        h.put(vtable + 0x70, h.hooks[payload.TARGETS[4]])
        h.put(0x14474A2A8, manager)
        h.put(manager + 0x60, 0)
        h.put(payload.ENTITY + 0x40, info_obj)
        h.put(payload.ENTITY + 0x48, 0)
        h.put(payload.ENTITY + 0x68, 0)
        for offset, prop, value in ((0x38, 0x284000, 0x285000),
                                    (0x50, 0x284100, 0x285100),
                                    (0x58, 0x284200, 0x285200),
                                    (0x60, 0x284300, 0x285300)):
            h.put(payload.ENTITY + offset, prop)
            h.put(prop + 0x38, value)
            h.put(prop + 0x48, 0x60, "<I")
        for address in (0x1405A1E40, 0x1432A7460, 0x1405A2590):
            h.code(address)

        def boundary(cpu, address, size, data):
            if address in (0x1405A1E40, 0x1432A7460):
                cpu.reg_write(UC_X86_REG_RAX, info_obj)

        for address in (0x1405A1E40, 0x1432A7460):
            h.cpu.hook_add(UC_HOOK_CODE, boundary, begin=address, end=address)
        return update

    def test_native_game_info_update_publishes_gate_without_admin_changes_or_flicker(self):
        h = self.h
        update = self.prepare_native_game_info_update()
        for admin in (0, 1):
            for state in (0, 4, 12, 16, 17):
                with self.subTest(admin=admin, state=state):
                    h.native_info = bytes(16) + bytes([admin, 1, 0]) + bytes(13)
                    h.put(payload.ROOT + 0x90, state, "<I")
                    h.call(update, payload.ENTITY)
                    self.assertEqual(h.get(0x285000, "<B"), int(4 <= state < 17))
                    self.assertEqual(h.get(0x285100, "<B"), admin)
                    self.assertEqual(h.get(0x285200, "<B"), 1)
                    self.assertEqual(h.get(0x285300, "<B"), 0)
                    h.writes.clear()
                    h.call(update, payload.ENTITY)
                    self.assertFalse(h.writes, "unchanged native outputs publish no false/true cycle")
        before = h.info_calls
        h.put(payload.ENTITY + 0x18, 0, "<I")
        h.call(update, payload.ENTITY)
        self.assertEqual(h.info_calls, before, "inactive entity retains native behavior")

    def test_native_game_info_provider_missing_presence_only_changes_local_gate(self):
        h = self.h
        provider = payload.TARGETS[4]
        h.code(provider, native_bytes(provider, 0x147))
        h.originals[h.hooks[provider]] = provider
        h.put(P + 0x10, V)
        h.put(V + 0x2C8, 0)
        for caller, expected in ((payload.GAME_INFO_CALLER, 1), (payload.STOP, 0)):
            h.cpu.mem_write(payload.INFO, bytes(32))
            h.call(h.hooks[provider], P, payload.INFO, caller=caller)
            self.assertEqual(bytes(h.cpu.mem_read(payload.INFO, 32)), bytes([expected]) + bytes(31))

    def test_native_publisher_rule_lock_preserves_availability_and_equipped(self):
        h = self.h
        publisher = 0x140CB2E30
        h.code(publisher, native_bytes(publisher, 0x1C8))
        for available in (0, 1):
            for equipped in (0, 1):
                for locked in (0, 1):
                    with self.subTest(available=available, equipped=equipped, locked=locked):
                        h.writes.clear()
                        h.call(publisher, payload.ENTITY, available, equipped, 0, 0,
                               0, 0, locked, 0, 0)
                        self.assertEqual(h.get(payload.VALID_VALUE, "<B"), available)
                        self.assertEqual(h.get(payload.EQUIPPED_VALUE, "<B"), equipped)
                        self.assertEqual(h.get(payload.RULE_VALUE, "<B"), locked)
                        self.assertEqual(h.get(payload.VALUE, "<B"),
                                         int(bool(available and not equipped and not locked)))

    def test_preview_and_restored_rules_keep_equipment(self):
        h = self.h
        h.call(h.hooks[payload.TARGETS[1]], P, 0, OUT, C, 1, 0)
        self.assertEqual(len(self.appended), 6)
        self.appended.clear()
        h.put(payload.SYNCED + 0xE9, 1, "<B")
        h.call(h.hooks[payload.TARGETS[1]], P, 0, OUT, C, 1, 0, caller=payload.SYNC_CALLERS[0])
        self.assertEqual(len(self.appended), 6)

    def test_extra_infantry_loadout_keeps_melee_in_both_outputs(self):
        h = self.h
        self.extra_count = 2
        for i in range(2):
            h.put(EXTRAS + i * 16, 7 + i, "<I")
            h.put(EXTRAS + i * 16 + 8, ASSETS + i * 0x200)
        h.call(h.hooks[payload.TARGETS[1]], P, 0, OUT, C, 1, 0, caller=payload.SYNC_CALLERS[1])
        self.assertEqual(self.extra_network, [ASSETS, ASSETS + 0x200])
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
