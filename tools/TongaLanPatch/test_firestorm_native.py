"""Run the built method and BFV Dakar logic offline against a local code snapshot."""
import argparse
import hashlib
import struct
from pathlib import Path

from unicorn import Uc, UC_ARCH_X86, UC_MODE_64, UC_HOOK_CODE
from unicorn.x86_const import (UC_X86_REG_RAX, UC_X86_REG_RCX, UC_X86_REG_RDX,
                               UC_X86_REG_R8, UC_X86_REG_R9, UC_X86_REG_RSP,
                               UC_X86_REG_RIP, UC_X86_REG_XMM0)

from build_firestorm_runtime import EXTERNALS, SITE
from build_lan_runtime import PE

GAME = 0x140000000
DLL = 0x180000000
SNAPSHOT = "b4a6df1eded0cf5b4c0aecbabdc69586fc916919c470251c41e08c404593bae8"


def test(runtime, image):
    game = image.read_bytes()
    if hashlib.sha256(game).hexdigest() != SNAPSHOT:
        raise ValueError("Expected the matching offline BFV code snapshot")
    cpu = Uc(UC_ARCH_X86, UC_MODE_64)
    for base, data, size in [(GAME, game, 0x5100000), (DLL, runtime.read_bytes(), 0xa00000)]:
        cpu.mem_map(base, size)
        for section in PE(data).sections:
            pos, length = section["ptr"], section["size"]
            if section["va"] + length <= size and length:
                cpu.mem_write(base + section["va"], data[pos:pos + length])
    cpu.mem_map(0x100000, 0x400000)
    read, write = cpu.mem_read, cpu.mem_write

    def put(a, v, fmt="Q"):
        write(a, struct.pack("<" + fmt, v))

    def get(a, fmt="Q"):
        return struct.unpack("<" + fmt, read(a, struct.calcsize("<" + fmt)))[0]

    server, level, manager, dispatcher, topic, listener, entity = range(0x100000, 0x107000, 0x1000)
    attrs, slots, created, roster, settings = range(0x110000, 0x115000, 0x1000)
    put(GAME + 0x4769960, server)
    put(GAME + 0x43d90f8, settings)
    put(GAME + 0x4658090, settings)
    put(server + 0x30, level)
    put(server + 0x60, manager)
    put(server + 0x10, dispatcher)
    put(level + 0x30, attrs)
    put(attrs - 4, 1, "I")
    put(attrs, attrs + 0x40)
    put(attrs + 8, attrs + 0x80)
    write(attrs + 0x40, b"GameMode\0")
    put(dispatcher + 0x98, topic)
    put(topic + 0x20, 0xf3c93dd3, "I")
    put(topic + 0x40, listener)
    put(listener + 0x20, entity + 0x58)
    put(listener + 0x28, 0xf3c93dd3, "I")
    put(entity, GAME + 0x3612e60)
    put(entity + 0x58, GAME + 0x3612fa8)
    put(manager + 0x2b0, slots)
    put(manager + 0x2b8, slots + 60 * 8)
    put(DLL + EXTERNALS["created_manager"], manager)
    put(DLL + EXTERNALS["created_begin"], created)
    for i in range(60):
        player = 0x200000 + i * 0x2000
        put(slots + i * 8, player)
        if i:
            put(created + (i - 1) * 40, player)
    method = []
    result = []
    events = []
    # Model external Lua, locks, weak-reference allocation, clock, network
    # and event sinks. The roster algorithms, readiness test, native timer
    # and cancellation run directly from the supplied BFV image.
    services = {DLL + v for k, v in EXTERNALS.items() if not k.startswith("created_")}
    services.update(GAME + i for i in [
        0x5bcc50, 0x5be4a0, 0x58db10, 0x6b9d60, 0x84e930, 0x581ab0, 0x581b80,
        0x179d6c0, 0x1b899b0, 0x1b9a7c0, 0x569f30, 0x196cbe0, 0x1b8da40, 0x1b90050])
    requested = 0

    def service(uc, address, size, user):
        a, b, c, d, sp = [uc.reg_read(r) for r in (
            UC_X86_REG_RCX, UC_X86_REG_RDX, UC_X86_REG_R8, UC_X86_REG_R9, UC_X86_REG_RSP)]
        value = 0
        if address == DLL + EXTERNALS["register_methods"]:
            assert bytes(read(get(c + 160), 22)) == b"SyncFirestormPreRound\0"
            method.append(get(c + 168))
        elif address == DLL + EXTERNALS["check_integer"]:
            assert b == 1
            value = requested
        elif address == DLL + EXTERNALS["push_integer"]:
            result.append((b & 0xffffffff) - (0x100000000 if b & 0x80000000 else 0))
        elif address == GAME + 0x58db10:
            assert b == GAME + 0x4e651d0
            value = settings
        elif address == GAME + 0x6b9d60:
            put(b + 0x100, b + 8)
            put(a, b + 0x100)
            value = a
        elif address == GAME + 0x179d6c0:
            uc.reg_write(UC_X86_REG_XMM0, 0x42c80000)  # 100 seconds
        elif address == GAME + 0x1b9a7c0:
            events.append(d & 0xffffffff)
        elif address == GAME + 0x569f30:
            value = settings + 0x500  # optional skip timer disabled
        uc.reg_write(UC_X86_REG_RAX, value)
        uc.reg_write(UC_X86_REG_RIP, get(sp))
        uc.reg_write(UC_X86_REG_RSP, sp + 8)

    for addr in services:
        cpu.hook_add(UC_HOOK_CODE, service, begin=addr, end=addr)

    def call(addr):
        sp = 0x4ffe08
        put(sp, 0x4fff00)
        cpu.reg_write(UC_X86_REG_RSP, sp)
        cpu.reg_write(UC_X86_REG_R8, DLL + 0x552ca0)
        result.clear()
        try:
            cpu.emu_start(addr, 0x4fff00, count=2000000)
        except Exception:
            print("Emulation stopped at", hex(cpu.reg_read(UC_X86_REG_RIP)))
            raise
        assert cpu.reg_read(UC_X86_REG_RIP) == 0x4fff00
        return result.copy()

    call(DLL + SITE + 5 + get(DLL + SITE + 1, "i"))
    for mode in ("DakarSolo0", "DakarDuo0", "DakarSquad0"):
        write(attrs + 0x80, mode.encode() + b"\0")
        put(entity + 0xd8, 0x31, "B")
        put(entity + 0xa0, roster)
        put(entity + 0xa8, roster + 8)
        put(entity + 0xb0, roster + 64 * 8)
        put(roster, 0x200100)
        put(0x200100, 0x200008)
        put(entity + 0xc0, 64, "I")
        put(entity + 0xc8, 30, "I")
        put(entity + 0xd0, 0)
        put(level + 0x58, 1, "B")  # require Ready
        put(settings + 0x116, 1, "B")
        put(DLL + EXTERNALS["created_end"], created + 58 * 40)
        events.clear()
        requested = 0
        assert call(method[0]) == [2, 1, 0, 64, 0], result
        requested = 1
        put(settings + 0x116, 0, "B")
        assert call(method[0]) == [-2, 1, 0, 64, 0], result
        put(settings + 0x116, 1, "B")
        assert call(method[0]) == [1, 59, 58, 64, 0], result
        assert not events
        put(DLL + EXTERNALS["created_end"], created + 59 * 40)
        for _ in range(2):
            assert call(method[0]) == [1, 60, 59, 60, 1], result
        assert events == [0xfba702b7, 0x59247a10], events
        assert get(entity + 0xd0, "f") == 30 and get(entity + 0xd4, "f") == 130
        assert get(entity + 0xd8, "B") == 0x3d
        requested = 0
        assert call(method[0]) == [2, 1, 0, 60, 0], result
        assert events[-1] == 0xef3c8d
        print("PASS", mode, "59 Bots + 1 human, BFV timer, two start events, no duplicate, cancellation")
    write(attrs + 0x80, b"Conquest0\0")
    requested = 1
    assert call(method[0]) == [0] * 5
    print("PASS non-Dakar isolation")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--runtime", type=Path, required=True)
    parser.add_argument("--snapshot", type=Path, required=True)
    args = parser.parse_args()
    test(args.runtime, args.snapshot)
