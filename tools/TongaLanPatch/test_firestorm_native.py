"""Run the built method and BFV Dakar logic offline against a local code snapshot."""
import argparse
import hashlib
import struct
from pathlib import Path

from unicorn import Uc, UC_ARCH_X86, UC_MODE_64, UC_HOOK_CODE
from unicorn.x86_const import (UC_X86_REG_RAX, UC_X86_REG_RCX, UC_X86_REG_RDX,
                               UC_X86_REG_R8, UC_X86_REG_R9, UC_X86_REG_RSP,
                               UC_X86_REG_RIP, UC_X86_REG_XMM0, UC_X86_REG_XMM1, UC_X86_REG_R13)

from build_firestorm_runtime import EXTERNALS, ROSTER_TEAM_CHECK, SITE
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
    handle, soldier, loot, kind, loot_data, physics = range(0x300000, 0x306000, 0x1000)
    player = 0x202000
    transfers = []
    alive, down, clear, capacity = True, False, True, True
    locks = []
    # Model external Lua, locks, weak-reference allocation, clock, network
    # and event sinks. The roster algorithms, readiness test, native timer
    # and cancellation run directly from the supplied BFV image.
    services = {DLL + v for k, v in EXTERNALS.items() if not k.startswith("created_")}
    services.update(GAME + i for i in [
        0x5bcc50, 0x5be4a0, 0x58db10, 0x6b9d60, 0x84e930, 0x581ab0, 0x581b80,
        0x179d6c0, 0x1b899b0, 0x1b9a7c0, 0x569f30, 0x196cbe0, 0x1b8da40, 0x1b90050,
        0x185e880, 0x20e77c0, 0x1ec60f0, 0x17c5290, 0x20fc4b0])
    services.update([0x310000, 0x310010, 0x310020])
    requested = 0
    clock = 100
    skip = threshold = short_time = 0

    def service(uc, address, size, user):
        a, b, c, d, sp = [uc.reg_read(r) for r in (
            UC_X86_REG_RCX, UC_X86_REG_RDX, UC_X86_REG_R8, UC_X86_REG_R9, UC_X86_REG_RSP)]
        value = 0
        if address == DLL + EXTERNALS["register_methods"]:
            assert bytes(read(get(c + 160), 22)) == b"SyncFirestormPreRound\0"
            assert bytes(read(get(c + 176), 14)) == b"ReadFirestorm\0"
            assert bytes(read(get(c + 192), 19)) == b"TryFirestormPickup\0"
            assert bytes(read(get(c + 208), 18)) == b"ReadFirestormLoot\0" and not get(c + 224)
            method.extend((get(c + 168), get(c + 184), get(c + 200), get(c + 216)))
        elif address == DLL + EXTERNALS["check_userdata"]:
            assert b == 1 and bytes(read(c, 20)) == b"ServerSoldierEntity\0"
            value = handle
        elif address == DLL + EXTERNALS["check_entity"]:
            assert c in (1, 2) and not locks
            put(a, loot)
            put(a + 8, 21)
        elif address == DLL + EXTERNALS["entity_mutex"]:
            value = handle + 0x100
        elif address == DLL + EXTERNALS["lock_registry"]:
            assert not locks
            locks.append(a)
        elif address == DLL + EXTERNALS["resolve_entity"]:
            assert locks and get(a) == loot and get(a + 8) == 21
            value = loot
        elif address == DLL + EXTERNALS["unlock_registry"]:
            assert locks.pop() == a
        elif address == GAME + 0x185e880:
            assert a == soldier + 0x3b8
            value = int(alive)
        elif address == GAME + 0x20e77c0:
            assert a == soldier
            value = int(down)
        elif address == GAME + 0x17c5290:
            assert not locks and a == physics and c == 1 and get(sp + 56, "I") == 0xb5
            assert abs(get(d + 4, "f") - 1.6) < 0.001
            assert 1.0 < get(get(sp + 40), "f") < 1.5
            put(get(sp + 48) + 48, 2 if clear else 0.25, "f")
        elif address == GAME + 0x20fc4b0:
            assert a == soldier + 0x660 and c == 0
            write(b, bytes(64))
        elif address == 0x310000:
            assert a == kind
            value = GAME + 0x4cd6060
        elif address == 0x310010:
            assert (a, b) == (kind, soldier)
            value = int(capacity)
        elif address == 0x310020:
            assert (a, b) == (kind, soldier) and not locks
            transfers.append((a, b))
            put(loot + 0x1c1, 0, "B")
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
            uc.reg_write(UC_X86_REG_XMM0, struct.unpack("<I", struct.pack("<f", clock))[0])
        elif address == GAME + 0x1b9a7c0:
            events.append(d & 0xffffffff)
        elif address == GAME + 0x569f30:
            if a > 0x4f0000:  # No dynamic binding in the offline level
                assert not get(a)
                uc.reg_write(UC_X86_REG_RAX, get(a + 8))
                uc.reg_write(UC_X86_REG_RIP, get(sp))
                uc.reg_write(UC_X86_REG_RSP, sp + 8)
                return
            key = a - entity
            assert b == GAME + (0x4bd9c00 if key == 0xf8 else 0x4bd9ab0)
            value = settings + 0x500 + key
            put(value, {0xf8: skip, 0x108: threshold, 0x118: short_time}[key], "I")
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
        if method and addr == method[0]:
            assert len(result) == 10
        return result[:5]

    assert bytes(read(DLL + ROSTER_TEAM_CHECK, 11)) == bytes.fromhex("8b93481c000083fa407723")
    call(DLL + SITE + 5 + get(DLL + SITE + 1, "i"))
    area, flight, layer, data, route = range(0x130000, 0x135000, 0x1000)
    write(attrs + 0x80, b"Conquest0\0")
    assert not call(method[1])
    write(attrs + 0x80, b"DakarDuo0\0")
    put(server + 0x28, settings)
    for obj, offset, table, sub, field, side in (
        (area, 0x1b8, 0x3655358, 0x3655518, data, 0),
        (flight, 0x148, 0x3612970, 0x3612b18, route, 8)
    ):
        node = obj + 0x400
        put(listener + side, node)
        put(node + 0x20, obj + offset)
        put(node + 0x28, 0xf3c93dd3, "I")
        put(obj + offset, GAME + sub)
        put(obj, GAME + table)
        put(obj + 0x20, layer)
        put(obj + 0x28, field)
    put(area + 0x78, 2, "I")
    put(area + 0x7c, 120, "f")
    put(area + 0x80, 1, "I")
    for off, v in ((0x30, -120), (0x38, 40), (0x50, 80), (0x58, 60),
                   (0x60, 700), (0x68, 300), (0x6c, 40)):
        put(area + off, v, "f")
    put(route + 0xec, 1, "B")
    for off, v in ((0x30, -1500), (0x38, 55), (0x40, 1500), (0x48, 60),
                   (0x80, -500), (0x84, 600), (0x88, 58)):
        put(route + off, v, "f")
    for phase in (2, 3, 4):
        put(area + 0x78, phase, "I")
        cpu.reg_write(UC_X86_REG_RCX, area)
        cpu.reg_write(UC_X86_REG_XMM1, struct.unpack("<I", struct.pack("<f", clock))[0])
        call(GAME + 0x7dfff0)  # actual native stable / interpolated / final area
        call(method[1])
        expected = {2: [-1200, 400, 7000], 3: [-200, 500, 5000], 4: [800, 600, 3000]}
        assert result[:4] == [phase, 1, 20 if phase != 4 else -1, 0], result
        assert result[4:7] == expected[phase]
        assert result[7:10] == ([0]*3 if phase == 2 else expected[4])
        assert result[10:] == [1, -15000, 550, 15000, 600, -5000, 6000, 580], result
    put(data + 0xd8, 1, "B")
    put(area + 0x78, 2, "I")
    put(route + 0xec, 0, "B")
    call(method[1])
    assert result[3] == 1 and result[7:10] == expected[4] and not any(result[10:])
    put(area + 0x42c, 0x80000000, "I")
    call(method[1])
    assert result[0] == 0
    put(listener, 0)
    put(listener + 8, 0)
    print("PASS native zone interpolation, announcement, phase time and transport properties")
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
        for skip, threshold, short_time, expected in (
            (1, 60, 30, 30), (1, 64, 35, 35), (0, 60, 30, 171),
            (1, 60, 180, 171), (1, 64, 180, 171), (1, 99, 30, 171)
        ):
            clock = 100
            events.clear()
            put(entity + 0xd8, 0x31, "B")
            put(entity + 0xc0, 2, "I")
            put(entity + 0xc8, 180, "I")
            requested = 1
            put(DLL + EXTERNALS["created_end"], created + 20 * 40)
            assert call(method[0]) == [1, 21, 20, 2, 1], result
            assert result[5:] == [skip, threshold, short_time, 180, 0], result
            clock = 109
            put(entity + 0xd0, 171, "f")
            put(DLL + EXTERNALS["created_end"], created + 58 * 40)
            assert call(method[0]) == [1, 59, 58, 2, 1] and result[8] == 171
            put(DLL + EXTERNALS["created_end"], created + 59 * 40)
            assert call(method[0]) == [1, 60, 59, 2, 1] and result[8] == expected, result
            assert not (get(entity + 0xd8, "B") & 2)
            assert get(entity + 0xd4, "f") == clock + expected
            clock += 1
            put(entity + 0xd0, expected - 1, "f")
            call(method[0])
            assert result[8] == expected - 1 and get(entity + 0xd4, "f") == clock + expected - 1
            assert events == [0xfba702b7, 0x59247a10], events
            requested = 0
            assert call(method[0]) == [2, 1, 0, 2, 0], result
        print("PASS", mode, "late fill, configured skip, full room, opt-out, no timer extension")
        # A room filled entirely by Bot slots must also start the native
        # countdown once its effective roster reaches the room capacity.
        put(entity + 0xd8, 0x31, "B")
        put(entity + 0xa8, roster)
        put(entity + 0xc0, 64, "I")
        put(entity + 0xd0, 0, "f")
        for i in range(60):
            put(created + i * 40, 0x200000 + i * 0x2000)
        put(DLL + EXTERNALS["created_end"], created + 60 * 40)
        requested = 1
        put(settings + 0x116, 1, "B")
        events.clear()
        assert call(method[0]) == [1, 60, 60, 60, 1], result
        assert events == [0xfba702b7, 0x59247a10], events
        print("PASS", mode, "Bot-only roster, room-capacity correction and native timer")
        # Restore the shared fixture for the next Dakar playlist iteration.
        put(entity + 0xa8, roster + 8)
        for i in range(1, 60):
            put(created + (i - 1) * 40, 0x200000 + i * 0x2000)
        put(DLL + EXTERNALS["created_end"], created + 59 * 40)
        clock = 100
        skip = threshold = short_time = 0
    write(attrs + 0x80, b"Conquest0\0")
    requested = 1
    assert call(method[0]) == [0] * 5
    print("PASS non-Dakar isolation")
    # The compiled method and the game's single-item eligibility and distance
    # branches run here. Mock physics, inventory policy and the transfer sink.
    put(GAME + 0x4769968, physics)
    put(handle, soldier)
    put(handle + 8, player)
    put(handle + 16, 2, "I")
    put(player + 0x1d60, 2, "I")
    put(player + 0x1d68, soldier)
    put(soldier, GAME + 0x3a62638)
    put(soldier + 0x428, player)
    for offset in (0x178, 0x350, 0xc80):
        put(soldier + offset, physics)
    put(soldier + 0x40, physics + 0x100)
    put(loot + 0x40, physics + 0x200)
    put(loot, GAME + 0x3654b28)
    put(loot + 0x1a8, GAME + 0x3654dd8)
    put(loot + 0x1b8, GAME + 0x3654de0)
    put(loot + 0x1c1, 1, "B")
    put(loot + 0x218, kind)
    put(kind, kind + 0x100)
    put(kind + 0x100, 0x310000)
    put(kind + 0x140, 0x310010)
    put(kind + 0x150, 0x310020)
    put(kind + 8, loot_data)
    put(loot_data + 0xef, 1, "B")
    put(loot_data + 0xdc, 4, "f")
    put(physics + 0x240, 1.5, "f")
    put(loot + 0x250, 1.5, "f")
    put(listener, area + 0x400)
    put(area + 0x42c, 0, "I")
    assert call(method[2]) == [-2]
    write(attrs + 0x80, b"DakarSquad0\0")
    assert call(method[2]) == [-2]
    put(entity + 0xd8, 0, "B")
    put(handle + 8, 0x200000)
    assert call(method[2]) == [-3]
    put(handle + 8, player)
    alive = False
    assert call(method[2]) == [-3]
    alive, down = True, True
    assert call(method[2]) == [-3]
    down = False
    put(kind, GAME + 0x3702328)
    assert call(method[3]) == [-8]
    assert call(method[2]) == [-8]  # live model without a weapon
    put(kind + 0x28, kind + 0x200)
    put(kind + 0x30, kind + 0x2d8)
    assert call(method[2]) == [-8]  # slot without an unlock
    put(kind + 0x208, loot_data)
    assert call(method[3]) == [1] and not transfers
    put(physics + 0x240, 5, "f")
    assert call(method[2]) == [-5]
    put(kind, kind + 0x100)
    put(physics + 0x240, 1.5, "f")
    clear = False
    assert call(method[2]) == [-6]
    clear, capacity = True, False
    assert call(method[2]) == [1] and not transfers
    capacity = True
    put(loot_data + 0xdc, 0.2, "f")
    assert call(method[2]) == [1] and not transfers
    put(loot_data + 0xdc, 4, "f")
    assert call(method[2]) == [1] and len(transfers) == 1
    assert call(method[3]) == [-4] and len(transfers) == 1
    assert call(method[2]) == [-4] and len(transfers) == 1
    put(loot + 0x1c1, 1, "B")
    put(loot_data + 0xf3, 1, "B")
    assert call(method[2]) == [1] and len(transfers) == 2
    print("PASS compiled pickup entry, BFV inventory gate, distance, forced slot and single transfer dispatch")
    # Exercise the actual weapon vtable and slot selection up to the point
    # where BFV needs the live soldier inventory, without faking a slot gain.
    put(kind, GAME + 0x3702328)
    put(loot + 0x1c1, 1, "B")
    for slot, category in ((0, 0), (1, 5)):
        put(loot_data + 0x118, category, "I")
        put(loot_data + 0xb0, slot, "I")
        put(kind + 0x2b8, slot, "B")
        put(kind + 0x268, 0, "B")
        put(0x4ffe08, 0x4fff00)
        cpu.reg_write(UC_X86_REG_RSP, 0x4ffe08)
        cpu.emu_start(method[2], GAME + 0xd7d0cf, count=100000)
        assert cpu.reg_read(UC_X86_REG_RIP) == GAME + 0xd7d0cf
        assert cpu.reg_read(UC_X86_REG_R13) == soldier and not locks
        assert get(kind + 0x268, "B") == 0x10
    print("PASS BFV primary and sidearm weapon entry selection before live inventory transfer")

    # Run BFV's server team comparison and synced friendly-fire lookup,
    # stopping before the following damage processing or cleanup. This
    # checks eligibility, not the final health delta or network replication.
    put(GAME + 0x464c1e8, settings)
    put(GAME + 0x4765058 + 8, 0)
    for team_a, team_b, friendly_fire, accepted in (
        (1, 1, 0, False), (1, 3, 0, True), (3, 60, 0, True), (60, 60, 0, False),
        (60, 1, 0, True), (64, 64, 1, True)
    ):
        put(0x200000 + 0x1c48, team_a, "I")
        put(0x202000 + 0x1c48, team_b, "I")
        put(settings + 0x66, friendly_fire, "B")
        cpu.reg_write(UC_X86_REG_RSP, 0x4ffe08)
        cpu.reg_write(UC_X86_REG_R13, 0x200000)
        cpu.reg_write(UC_X86_REG_RCX, 0x202008)
        cpu.emu_start(GAME + 0x18a29a6, GAME + 0x18a29b9, count=4)
        branch = cpu.reg_read(UC_X86_REG_RIP)
        if branch == GAME + 0x18a29b9:
            cpu.emu_start(branch, GAME + 0x18a29c5, count=64)
            assert cpu.reg_read(UC_X86_REG_RIP) == GAME + 0x18a29c5
            cpu.emu_start(GAME + 0x18a29c5, GAME + 0x18a29c7, count=1)
            branch = cpu.reg_read(UC_X86_REG_RIP)
        assert branch in (GAME + 0x18a29c7, GAME + 0x18a29f8, GAME + 0x18a29f3), hex(branch)
        assert (branch != GAME + 0x18a29c7) == accepted, (team_a, team_b, friendly_fire)
    print("PASS BFV server friendly-fire branch, same and distinct native teams through 64")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--runtime", type=Path, required=True)
    parser.add_argument("--snapshot", type=Path, required=True)
    args = parser.parse_args()
    test(args.runtime, args.snapshot)
