"""Emulate V9's confirmed reset with synthetic BFV data. No game or player files."""
import struct
import unittest
from pathlib import Path

from unicorn import Uc, UC_ARCH_X86, UC_MODE_64, UC_HOOK_CODE
from unicorn.x86_const import UC_X86_REG_RAX, UC_X86_REG_RCX, UC_X86_REG_RDX, UC_X86_REG_R8, UC_X86_REG_RSP, UC_X86_REG_RIP

from build_lan_runtime import PE

RUNTIME = Path(__file__).resolve().parents[2] / "runtime" / "Tonga.dll"
BASE = 0x180000000
CONTEXT = BASE + 0x7EB1C8
REFRESH = 0x140ABF290
FLAG = 0x100000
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
        cpu.mem_map(BASE, 0x910000)
        for section in self.pe.sections:
            start = section["ptr"]
            cpu.mem_write(BASE + section["va"], self.image[start:start + section["size"]])
        cpu.mem_map(0x100000, 0x20000)
        cpu.mem_map(0x144650000, 0x20000)
        cpu.mem_map(REFRESH & ~4095, 4096)
        cpu.mem_write(REFRESH, b"\xc3")
        self.calls = []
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

    def refresh(self, cpu, addr, size, data):
        self.calls.append((cpu.reg_read(UC_X86_REG_RCX), cpu.reg_read(UC_X86_REG_RDX),
                           cpu.reg_read(UC_X86_REG_R8) & 255))

    def reset(self, target=None, confirmed=True):
        cpu = self.cpu
        before = cpu.mem_read(ROWS, 2 * STRIDE)
        self.word(FLAG + 4, int(confirmed))
        cpu.reg_write(UC_X86_REG_RAX, FLAG)
        cpu.reg_write(UC_X86_REG_RSP, 0x11FF00)
        # V9's check of the reset event through the actual UI refresh call.
        cpu.emu_start(BASE + 0x2954E5, BASE + 0x2955E2, count=50000)
        self.assertEqual(cpu.reg_read(UC_X86_REG_RIP), BASE + 0x2955E2)
        self.assertEqual(cpu.mem_read(FLAG + 4, 1), b"\0")
        if target is not None:
            for slot in SLOTS:
                p = target * STRIDE + 8 + slot
                before[p:p + 16] = bytes(16)
            self.assertEqual(self.calls, [(PROVIDER, TREE, 1)])
            self.assertEqual(cpu.mem_read(CONTEXT + 16, 8), struct.pack("<Q", ROWS + STRIDE * target + 8))
        else:
            self.assertEqual(self.calls, [])
        self.assertEqual(cpu.mem_read(ROWS, 2 * STRIDE), before)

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
        self.reset(confirmed=False)

    def test_stale_tree(self):
        self.put(CONTEXT, 0xDEADBEEF)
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
