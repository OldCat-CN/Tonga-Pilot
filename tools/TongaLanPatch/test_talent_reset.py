"""Emulate V9's confirmed reset with synthetic BFV data. No game or player files."""
import struct
import unittest
from pathlib import Path

from unicorn import Uc, UC_ARCH_X86, UC_MODE_64, UC_HOOK_CODE
from unicorn.x86_const import (
    UC_X86_REG_RAX, UC_X86_REG_RCX, UC_X86_REG_RDX, UC_X86_REG_R8,
    UC_X86_REG_RSP, UC_X86_REG_RIP, UC_X86_REG_RSI,
)

from build_lan_runtime import PE

RUNTIME = Path(__file__).resolve().parents[2] / "runtime" / "Tonga.dll"
BASE = 0x180000000
CONTEXT = BASE + 0x7EB1C8
REFRESH = 0x140ABF290
ORIGINAL, DRAW = 0x100000, 0x100010
PROFILE = BASE + 0x88F7D0
LOAD, REMEMBER, COMMIT = BASE + 0x890142, BASE + 0x890316, BASE + 0x890469
REGISTER, RESOLVE = BASE + 0x2A8E10, BASE + 0x2A8F80
SHARED_SCREEN, EQUIPMENT_SCREEN = 0x140BF7EF3, 0x140BFB18A
OTHER_TREE, OTHER_MODEL = 0x10C010, 0x10D010
PROVIDER, MANAGER = 0x101000, 0x102000
INV = MANAGER + 0x108
TREES, MODELS, INDEX = 0x103000, 0x104000, 0x105000
ROWS, STRIDE = 0x106000, 1720
TREE, MODEL = 0x108010, 0x109010
SLOTS = [0x44C + 24 * i for i in range(7)]


def guid(n):
    return struct.pack("<4I", n, 0x30001, 0, 0x1973)


class ResetTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.image = RUNTIME.read_bytes()
        cls.pe = PE(cls.image)

    def put(self, addr, value, fmt="<Q"):
        self.cpu.mem_write(addr, struct.pack(fmt, value))

    def word(self, addr, value):
        self.put(addr, value, "<I")

    def setUp(self):
        cpu = self.cpu = Uc(UC_ARCH_X86, UC_MODE_64)
        cpu.mem_map(BASE, struct.unpack_from("<I", self.image, self.pe.opt + 56)[0])
        for section in self.pe.sections:
            start = section["ptr"]
            cpu.mem_write(BASE + section["va"], self.image[start:start + section["size"]])
        cpu.mem_map(0x100000, 0x20000)
        cpu.mem_map(0x144650000, 0x20000)
        cpu.mem_map(REFRESH & ~4095, 4096)
        # Route the simulated refresh through V9's actual profile callback.
        # Stub only the game's redraw and the profile storage boundary.
        cpu.mem_write(REFRESH, b"\xe9" + struct.pack("<i", PROFILE - REFRESH - 5))
        cpu.mem_write(DRAW, b"\xc3")
        self.choices = []
        self.calls = []
        self.forwarded = []
        self.registrations = []
        self.rebuild = None
        for addr in (REGISTER, RESOLVE, ORIGINAL, LOAD, REMEMBER, COMMIT):
            cpu.mem_write(addr, b"\xc3")
            cpu.hook_add(UC_HOOK_CODE, self.on_call, begin=addr, end=addr)
        # Exercise the DLL's actual V9 registrations, including removal of
        # the dialog watcher that could act on a different equipment item.
        cpu.reg_write(UC_X86_REG_RSP, 0x11FF00)
        cpu.reg_write(UC_X86_REG_RSI, 0x1409A1F50)
        cpu.emu_start(BASE + 0x29424E, BASE + 0x294277, count=50)
        self.assertEqual(self.registrations, [(0x140AC1920, BASE + 0x295480)])
        self.action = self.registrations[0][1]
        self.put(PROVIDER, 0x143681738)
        cpu.hook_add(UC_HOOK_CODE, self.refresh, begin=REFRESH, end=REFRESH)
        self.put(0x144667578, PROVIDER)
        self.put(0x14465C590, MANAGER)
        self.put(PROVIDER + 32, MANAGER)
        self.put(MANAGER, 0x143686E40)
        self.put(INV, 0x143652988)
        self.put(INV + 48, ROWS)
        self.put(INV + 56, ROWS + STRIDE * 2)
        self.put(PROVIDER + 0x280, TREES)
        self.word(PROVIDER + 0x288, 5)
        self.put(TREES + 8, TREE - 16)
        cpu.mem_write(TREE - 16, guid(2))
        cpu.mem_write(TREE + 16, guid(2))
        self.put(CONTEXT, TREE)
        self.put(INV + 0xE8, INDEX)
        self.word(INV + 0xF0, 5)
        for i in range(2):
            row = ROWS + STRIDE * i
            self.word(row, 0x1000000 + i)
            self.word(row + 48, 0x1000000 + i)
            self.word(row + 52, 1)
            for j, slot in enumerate(SLOTS):
                self.word(row + 8 + slot - 4, j + 1)
                cpu.mem_write(row + 8 + slot, guid(400 + 10 * i + j))
                self.word(row + 8 + slot + 16, 300)
        self.bind(1, 0)

    def bind(self, kind, i):
        self.word(TREE + 0x20, kind)
        self.cpu.mem_write(TREE + (0x34 if kind == 1 else 0x24), guid(8))
        table = 0x130 if kind == 1 else 0x1C0
        self.put(PROVIDER + table, MODELS)
        self.word(PROVIDER + table + 8, 5)
        self.put(MODELS + 2 * 8, MODEL - 16)
        self.cpu.mem_write(MODEL - 16, guid(8))
        asset, instance = guid(9), guid(9 if kind == 1 else 14)
        self.cpu.mem_write(MODEL + 16, asset + instance)
        self.put(INDEX + 3 * 8, 0x10A000)
        self.cpu.mem_write(0x10A000, asset + (bytes(16) if kind == 1 else instance))
        self.word(0x10A020, 0x1000000 + i)
        self.cpu.mem_write(ROWS + STRIDE * i + 16, asset + instance)

    def stale_selection(self, kind):
        # Both trees and inventory rows are valid. Leave V9 on a different
        # weapon or vehicle, including a fully specialized previous item.
        cpu = self.cpu
        self.put(TREES + 2 * 8, OTHER_TREE - 16)
        cpu.mem_write(OTHER_TREE - 16, guid(3))
        cpu.mem_write(OTHER_TREE + 16, guid(3))
        self.word(OTHER_TREE + 0x20, kind)
        cpu.mem_write(OTHER_TREE + (0x34 if kind == 1 else 0x24), guid(7))
        table = 0x130 if kind == 1 else 0x1C0
        self.put(PROVIDER + table, MODELS)
        self.word(PROVIDER + table + 8, 5)
        self.put(MODELS + 8, OTHER_MODEL - 16)
        cpu.mem_write(OTHER_MODEL - 16, guid(7))
        cpu.mem_write(OTHER_MODEL + 16, guid(11) + guid(12))
        self.put(INDEX + 8, 0x10E000)
        cpu.mem_write(0x10E000, guid(11) + guid(12))
        self.word(0x10E020, 0x1000001)
        cpu.mem_write(ROWS + STRIDE + 16, guid(11) + guid(12))
        self.put(CONTEXT, OTHER_TREE)
        self.put(CONTEXT + 8, PROVIDER)
        self.put(CONTEXT + 16, ROWS + STRIDE + 8)

    def on_call(self, cpu, addr, size, data):
        args = cpu.reg_read(UC_X86_REG_RCX), cpu.reg_read(UC_X86_REG_RDX)
        if addr == REGISTER:
            self.registrations.append(args)
        elif addr == RESOLVE:
            callbacks = {self.action: ORIGINAL, PROFILE: DRAW}
            self.assertEqual(args[1], 0)
            cpu.reg_write(UC_X86_REG_RAX, callbacks[args[0]])
        elif addr == LOAD:
            cpu.reg_write(UC_X86_REG_RAX, 1)
        elif addr == REMEMBER:
            self.choices.append(struct.unpack("<16s16sII16s", cpu.mem_read(args[0], 56)))
        elif addr == COMMIT:
            self.commits += 1
        else:
            self.forwarded.append((*args, cpu.reg_read(UC_X86_REG_R8) & 255))
            if self.rebuild:
                self.rebuild()
                self.after_original = cpu.mem_read(ROWS, 2 * STRIDE)

    def refresh(self, cpu, addr, size, data):
        # V9 distinguishes a reset from a selection by this return address.
        self.assertEqual(cpu.mem_read(cpu.reg_read(UC_X86_REG_RSP), 8),
                         struct.pack("<Q", BASE + 0x2955E2))
        self.calls.append((cpu.reg_read(UC_X86_REG_RCX), cpu.reg_read(UC_X86_REG_RDX),
                           cpu.reg_read(UC_X86_REG_R8) & 255))

    def reset(self, target=None, *, request=TREE + 16, caller=SHARED_SCREEN, mode=0):
        cpu = self.cpu
        self.after_original = cpu.mem_read(ROWS, 2 * STRIDE)
        previous = cpu.mem_read(CONTEXT, 24)
        self.choices.clear()
        self.commits = 0
        self.calls.clear()
        self.forwarded.clear()
        stack = 0x11FEF8
        self.put(stack, caller)
        cpu.reg_write(UC_X86_REG_RSP, stack)
        cpu.reg_write(UC_X86_REG_RCX, PROVIDER)
        cpu.reg_write(UC_X86_REG_RDX, request)
        cpu.reg_write(UC_X86_REG_R8, mode)
        cpu.mem_map(caller & ~4095, 4096)
        cpu.emu_start(self.action, caller, count=50000)
        cpu.mem_unmap(caller & ~4095, 4096)
        self.assertEqual(cpu.reg_read(UC_X86_REG_RIP), caller)
        self.assertEqual(cpu.reg_read(UC_X86_REG_RSP), stack + 8)
        self.assertEqual(self.forwarded, [(PROVIDER, request, mode)])
        expected_rows = self.after_original
        if target is not None:
            owner = bytes(expected_rows[target * STRIDE + 16:target * STRIDE + 32])
            expected = []
            for tier, slot in enumerate(SLOTS):
                p = target * STRIDE + 8 + slot
                if struct.unpack_from("<I", expected_rows, p - 4)[0] == tier + 1:
                    expected.append((owner, bytes(16), 100 + tier, 0, bytes(16)))
                expected_rows[p:p + 16] = bytes(16)
            self.assertEqual(self.choices, expected)
            self.assertEqual(self.commits, 1)
            tree = request - 16
            self.assertEqual(self.calls, [(PROVIDER, tree, 1)])
            self.assertEqual(cpu.mem_read(CONTEXT, 24),
                             struct.pack("<QQQ", tree, PROVIDER, ROWS + STRIDE * target + 8))
        else:
            self.assertEqual(self.calls, [])
            self.assertEqual(self.choices, [])
            self.assertEqual(self.commits, 0)
            self.assertEqual(cpu.mem_read(CONTEXT, 24), previous)
        self.assertEqual(cpu.mem_read(ROWS, 2 * STRIDE), expected_rows)

    def rebuild_tree(self):
        # Execute the actual V9 first-bind path, which discards a cached item.
        self.put(CONTEXT, 0)
        self.put(CONTEXT + 16, ROWS + 8)
        self.cpu.reg_write(UC_X86_REG_RAX, TREE)
        self.cpu.emu_start(BASE + 0x2945B3, BASE + 0x29466A, count=100)
        self.assertEqual(self.cpu.mem_read(CONTEXT, 8), struct.pack("<Q", TREE))
        self.assertEqual(self.cpu.mem_read(CONTEXT + 16, 8), bytes(8))

    def test_first_weapon(self):
        self.rebuild_tree()
        self.reset(0)

    def test_first_vehicle(self):
        self.bind(2, 0)
        self.rebuild_tree()
        self.reset(0)

    def test_switched_item(self):
        self.bind(2, 1)
        self.put(CONTEXT + 8, PROVIDER)
        self.put(CONTEXT + 16, ROWS + 8)
        self.reset(1)

    def test_already_bound(self):
        self.put(CONTEXT + 8, PROVIDER)
        self.put(CONTEXT + 16, ROWS + 8)
        self.reset(0)

    def test_cancel(self):
        self.put(CONTEXT + 8, PROVIDER)
        self.put(CONTEXT + 16, ROWS + 8)
        # Dismissing a popup does not identify a confirmed UI request.
        self.reset(caller=0x141BA59E8)

    def test_stale_tree(self):
        self.reset(request=0xDEADBEEF)

    def test_weapon_after_vehicle(self):
        self.stale_selection(2)
        self.reset(0)
        self.reset(1, request=OTHER_TREE + 16, caller=EQUIPMENT_SCREEN, mode=1)

    def test_vehicle_after_weapon(self):
        self.bind(2, 0)
        self.stale_selection(1)
        self.reset(0, caller=EQUIPMENT_SCREEN)
        self.reset(1, request=OTHER_TREE + 16)

    def test_four_and_six_tier_equipment(self):
        self.stale_selection(2)
        for index, tiers in enumerate((4, 6)):
            for slot in SLOTS[tiers:]:
                self.cpu.mem_write(ROWS + STRIDE * index + 8 + slot - 4, bytes(24))
        self.reset(0)
        self.reset(1, request=OTHER_TREE + 16)

    def test_same_type_switch(self):
        self.stale_selection(1)
        self.reset(0, mode=1)

    def test_unknown_cached_tree(self):
        self.put(CONTEXT, 0xDEADBEEF)
        self.reset(0)

    def test_no_preview(self):
        self.put(CONTEXT, 0)
        self.reset(0)

    def test_rebuilt_during_action(self):
        self.rebuild = lambda: self.put(TREES + 8, 0)
        self.reset()

    def test_reused_address(self):
        def replace():
            self.cpu.mem_write(TREE - 16, guid(12))
            self.cpu.mem_write(TREE + 16, guid(12))
        self.rebuild = replace
        self.reset()

    def test_duplicate_tree_key(self):
        self.cpu.mem_write(OTHER_TREE - 16, guid(2))
        self.put(TREE - 16 + 0x180, OTHER_TREE - 16)
        self.reset()

    def test_duplicate_model(self):
        self.cpu.mem_write(OTHER_MODEL - 16, guid(8))
        self.put(MODEL - 16 + 0x108, OTHER_MODEL - 16)
        self.reset()

    def test_replaced_owner_during_action(self):
        def replace():
            # The new model, index and row agree, but this was not requested.
            self.cpu.mem_write(MODEL + 16, guid(19) * 2)
            self.cpu.mem_write(0x10A000, guid(19))
            self.cpu.mem_write(ROWS + 16, guid(19) * 2)
        self.rebuild = replace
        self.reset()

    def test_wrong_owner(self):
        self.cpu.mem_write(ROWS + 16, guid(100))
        self.reset()

    def test_wrong_instance(self):
        self.bind(2, 0)
        self.cpu.mem_write(ROWS + 32, guid(100))
        self.reset()

    def test_key_mismatch(self):
        self.cpu.mem_write(TREE + 16, guid(100))
        self.reset()

    def test_duplicate_row_number(self):
        self.word(ROWS + STRIDE, 0x1000000)
        self.reset()

    def test_missing_owner(self):
        self.put(CONTEXT + 16, ROWS + 8)
        self.put(INDEX + 3 * 8, 0)
        self.reset()

    def test_invalid_row(self):
        self.word(ROWS + 48, 0x1000001)
        self.reset()

    def test_unknown_type(self):
        self.word(TREE + 0x20, 3)
        self.reset()

    def test_ambiguous_index(self):
        self.cpu.mem_write(0x10B000, bytes(self.cpu.mem_read(0x10A000, 40)))
        self.word(0x10B020, 0x1000001)
        self.put(0x10A028, 0x10B000)
        self.reset()

    def test_collision(self):
        self.cpu.mem_write(0x10B000, guid(4))
        self.put(0x10B028, 0x10A000)
        self.put(INDEX + 3 * 8, 0x10B000)
        self.reset(0)

    def test_wrong_manager(self):
        self.put(PROVIDER + 32, 0)
        self.reset()


if __name__ == "__main__":
    unittest.main()
