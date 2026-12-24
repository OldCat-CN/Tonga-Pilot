"""Optional offline execution of TONGA's actual MinHook registration stage.

The supplied BFV snapshot is read as data. Windows allocation, protection and
thread APIs are emulated. This never loads a DLL into an operating-system
process, enumerates threads, changes memory protection or connects to a room.
"""
import argparse
import hashlib
import struct
from pathlib import Path

from unicorn import Uc, UC_ARCH_X86, UC_MODE_64, UC_HOOK_CODE
from unicorn.x86_const import (
    UC_X86_REG_RAX, UC_X86_REG_RCX, UC_X86_REG_RDX, UC_X86_REG_R8,
    UC_X86_REG_R9, UC_X86_REG_RSP, UC_X86_REG_RIP,
)
from build_lan_runtime import PE
from test_restrictions_native import SNAPSHOT_SHA256
from test_restrictions_runtime import TARGETS, RUNTIME


class Installation:
    def __init__(self, game, runtime):
        self.cpu = Uc(UC_ARCH_X86, UC_MODE_64)
        self.mapped, self.imports = set(), {}
        self.heap = 0x70000000
        for base, data in ((0x140000000, game), (0x180000000, runtime)):
            pe = PE(data)
            size = struct.unpack_from("<I", data, pe.opt + 56)[0]
            self.cpu.mem_map(base, size)
            self.mapped.update(range(base, base + size, 4096))
            self.cpu.mem_write(base, data[:4096])
            for section in pe.sections:
                self.cpu.mem_write(base + section["va"], data[section["ptr"]:section["ptr"] + section["size"]])
        self.pe, self.runtime = PE(runtime), runtime
        self.read_imports()
        self.cpu.hook_add(UC_HOOK_CODE, self.windows_api, begin=0x60000000, end=0x60010000)

    def map(self, address, size):
        for page in range(address & ~4095, (address + size + 4095) & ~4095, 4096):
            if page not in self.mapped:
                self.cpu.mem_map(page, 4096)
                self.mapped.add(page)

    def put(self, address, value, fmt="<Q"):
        self.map(address, struct.calcsize(fmt))
        self.cpu.mem_write(address, struct.pack(fmt, value))

    def get(self, address, fmt="<Q"):
        return struct.unpack(fmt, self.cpu.mem_read(address, struct.calcsize(fmt)))[0]

    def allocate(self, size):
        address = self.heap
        self.heap += (max(size, 1) + 4095) & ~4095
        self.map(address, self.heap - address)
        return address

    def read_imports(self):
        pe, data = self.pe, self.runtime
        rva = struct.unpack_from("<I", data, pe.opt + 120)[0]
        at = pe.rva_to_offset(rva)
        while True:
            original, _, _, name, first = struct.unpack_from("<IIIII", data, at)
            if not name:
                return
            index = 0
            while True:
                value = struct.unpack_from("<Q", data, pe.rva_to_offset(original or first) + index * 8)[0]
                if not value:
                    break
                if value >> 63:
                    label = "ordinal-" + str(value & 65535)
                else:
                    offset = pe.rva_to_offset(value + 2)
                    label = data[offset:data.index(b"\0", offset)].decode("ascii")
                stub = 0x60000000 + len(self.imports) * 16
                self.imports[stub] = label
                self.put(0x180000000 + first + index * 8, stub)
                self.map(stub, 16)
                self.cpu.mem_write(stub, b"\xc3")
                index += 1
            at += 20

    def windows_api(self, cpu, address, size, data):
        name = self.imports[address]
        rcx, rdx, r8, r9 = [cpu.reg_read(r) for r in (UC_X86_REG_RCX, UC_X86_REG_RDX, UC_X86_REG_R8, UC_X86_REG_R9)]
        if name == "HeapCreate":
            result = 0x12345
        elif name == "HeapAlloc":
            result = self.allocate(r8)
        elif name == "HeapReAlloc":
            result = self.allocate(r9)
            if r8:
                cpu.mem_write(result, bytes(cpu.mem_read(r8, min(4096, r9))))
        elif name == "VirtualAlloc":
            if rcx:
                self.map(rcx, rdx)
                result = rcx
            else:
                result = self.allocate(rdx)
        elif name == "VirtualQuery":
            allocated = (rcx & ~4095) in self.mapped
            cpu.mem_write(rdx, struct.pack("<QQIIQIIII", rcx & ~4095, rcx & ~4095,
                0x40 if allocated else 0, 0, 4096, 0x1000 if allocated else 0x10000,
                0x40 if allocated else 0, 0x1000000 if allocated else 0, 0))
            result = 48
        elif name == "GetSystemInfo":
            cpu.mem_write(rcx, bytes(48))
            for offset, value, fmt in ((4, 4096, "<I"), (8, 0x10000, "<Q"),
                (16, 0x7FFFFFFEFFFF, "<Q"), (40, 0x10000, "<I")):
                self.put(rcx + offset, value, fmt)
            result = 0
        elif name == "CreateToolhelp32Snapshot":
            result = 0xFFFFFFFFFFFFFFFF
        elif name in ("Thread32First", "Thread32Next", "Sleep", "_Mtx_lock", "_Mtx_unlock"):
            result = 0
        elif name == "VirtualProtect":
            if r9:
                self.put(r9, 0x40, "<I")
            result = 1
        elif name in ("GetCurrentProcess", "GetProcessHeap"):
            result = 0xFFFFFFFFFFFFFFFF
        elif name in ("GetCurrentProcessId", "GetCurrentThreadId"):
            result = 123
        elif name in ("HeapFree", "HeapDestroy", "VirtualFree", "FlushInstructionCache", "CloseHandle"):
            result = 1
        else:
            raise AssertionError("Unexpected emulated API " + name)
        cpu.reg_write(UC_X86_REG_RAX, result)

    def call(self, address, *args, stop=0x101000):
        stack = 0x100FF8
        self.map(0x100000, 8192)
        self.put(stack, stop)
        self.cpu.reg_write(UC_X86_REG_RSP, stack)
        for reg, value in zip((UC_X86_REG_RCX, UC_X86_REG_RDX, UC_X86_REG_R8, UC_X86_REG_R9), args):
            self.cpu.reg_write(reg, value)
        self.cpu.emu_start(address, stop, count=10000000)
        assert self.cpu.reg_read(UC_X86_REG_RIP) == stop, "emulation instruction limit"
        assert self.cpu.reg_read(UC_X86_REG_RSP) == stack + 8, "unbalanced Win64 stack"
        return self.cpu.reg_read(UC_X86_REG_RAX)

    def verify(self):
        base = 0x180000000
        tuples = self.allocate(4096)
        for offset, value in ((0, tuples), (8, tuples), (16, tuples + 4096)):
            self.put(base + 0x7EB708 + offset, value)
        at = self.pe.rva_to_offset(0x2941C0)
        entry = base + 0x2941C5 + struct.unpack_from("<i", self.runtime, at + 1)[0]
        self.call(entry, 0x140DD3E40, base + 0x294290)
        assert self.call(base + 0x2A8D70) & 255 == 1, "queued hooks were not enabled"
        end = self.get(base + 0x7EB710)
        rows = [struct.unpack("<QQQ", self.cpu.mem_read(at, 24)) for at in range(tuples, end, 24)]
        expected = [0x140DD3E40, *TARGETS, 0x1409E3BA0, 0x1409D9DA0, 0x1409E3850]
        assert [r[0] for r in rows] == expected, "unexpected hook registrations"
        for target, trampoline, callback in rows[1:]:
            assert trampoline not in (0, target, callback), "missing native trampoline"
            jump = bytes(self.cpu.mem_read(target, 5))
            assert jump[0] == 0xE9, "native entry was not patched"
            relay = target + 5 + struct.unpack_from("<i", jump, 1)[0]
            assert bytes(self.cpu.mem_read(relay, 6)) == b"\xff\x25\0\0\0\0", "unexpected relay"
            assert self.get(relay + 6) == callback, "relay points to a different callback"
            assert self.call(base + 0x2A8F80, callback, 0) == trampoline, "original callback lookup mismatch"
        print("PASS registration, seven added hooks, relays and original lookup")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--game-snapshot", type=Path, required=True)
    parser.add_argument("--runtime", type=Path, default=RUNTIME)
    args = parser.parse_args()
    game = args.game_snapshot.read_bytes()
    if hashlib.sha256(game).hexdigest().upper() != SNAPSHOT_SHA256:
        parser.error("Expected the verified BFV 3635338 offline snapshot")
    Installation(game, args.runtime.read_bytes()).verify()
