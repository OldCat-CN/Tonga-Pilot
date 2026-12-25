"""Exercise the packaged host path offline with a verified, separately supplied snapshot.

TONGA's JSON objects, BFV allocations, string storage and setting assets are
fixtures. BFV executes the override, lookup, type conversion and binding.
"""
import argparse
import hashlib
import re
import struct
from pathlib import Path

from unicorn import UC_HOOK_CODE
from unicorn.x86_const import UC_X86_REG_RAX, UC_X86_REG_RCX, UC_X86_REG_RDX, UC_X86_REG_R8, UC_X86_REG_XMM1
from test_restrictions_install import Installation, RUNTIME, SNAPSHOT_SHA256

BASE, BOOL, FLOAT = 0x180000000, 0x1446690E0, 0x1446690A8
MELEE, ASSAULT = "Generic_EnableMeleeWeapons", "Generic_EnableAssaultKit"
LAND, SEA = "Vehicle_AllowTransportLand", "Vehicle_AllowTransportSea"
INIT, REFRESH, CLIENT = 0x140E319EE, 0x140E3E432, 0x140AEE4A6
INITIAL_EXPORT, REFRESH_EXPORT, CLIENT_EXPORT = 0x140E31C1E, 0x140E3DF58, 0x140AF2133
STREAM_BOUNDARIES = (0x140570F50, 0x1423E7305, 0x140582640, 0x140585A10,
                     0x140588130, 0x140588830, 0x140583190)


class Host(Installation):
    def allocate(self, size):
        if not hasattr(self, "fixture_end"):
            self.fixture_end = self.heap + 0x1000000
            self.cpu.mem_map(self.heap, self.fixture_end - self.heap)
            self.mapped.update(range(self.heap, self.fixture_end, 4096))
        start = self.heap
        self.heap += (max(size, 64) + 15) & ~15
        assert self.heap <= self.fixture_end
        return start

    def entry(self, call):
        return BASE + call + 5 + self.get(BASE + call + 1, "<i")

    def string(self, data):
        raw = data.encode() if isinstance(data, str) else data
        address = self.allocate(len(raw) + 1)
        self.cpu.mem_write(address, raw + b"\0")
        return address

    def tree(self, entries):
        if not entries:
            return 0
        i = len(entries) // 2
        node = entries[i][1]
        self.put(node, self.tree(entries[i + 1:]))
        self.put(node + 8, self.tree(entries[:i]))
        return node

    def child(self, obj, name):
        key = obj, name
        if key not in self.items:
            self.items[key] = self.allocate(16)
        return self.items[key]

    def stub(self, cpu, address, size, data):
        x, y, z = (cpu.reg_read(r) for r in (UC_X86_REG_RCX, UC_X86_REG_RDX, UC_X86_REG_R8))
        result = x
        if address == BASE + 0xA660:
            name = bytes(cpu.mem_read(y, 64)).split(b"\0")[0].decode()
            result = self.child(x, name)
        elif address == BASE + 0x12AE0:
            cpu.mem_write(x, bytes(cpu.mem_read(y, 16)))
            self.items.update({(x, name): item for (parent, name), item in self.items.items() if parent == y})
        elif address == 0x141365800:
            result = self.allocate(y)
        elif address == 0x1423E72F3:
            a, b = bytes(cpu.mem_read(x, z)), bytes(cpu.mem_read(y, z))
            result = (a > b) - (a < b)
        elif address == 0x1423E72FF:
            cpu.mem_write(x, bytes(cpu.mem_read(y, z)))
        elif address == 0x140566F40:
            self.put(x, self.string(bytes(cpu.mem_read(y, z))))
        elif address in (0x14054B340, 0x14054B490):
            buf = self.get(x + 8) if address == 0x14054B340 else self.allocate(128)
            if address == 0x14054B490:
                self.put(x, buf)
            cpu.mem_write(buf, bytes(cpu.mem_read(y, z - y)) + b"\0")
            self.put(x + 8, buf + z - y)
        elif address == 0x140570F50:
            buf = self.allocate(y + 4)
            self.put(buf, y, "<I")
            self.put(x, buf + 4)
        elif address == 0x1423E7305:
            cpu.mem_write(x, bytes(z))
        elif address == 0x140588130:
            self.exported.append(y & 255)
        elif address == 0x140588830:
            bits = cpu.reg_read(UC_X86_REG_XMM1) & 0xFFFFFFFF
            self.exported.append(struct.unpack("<f", struct.pack("<I", bits))[0])
        cpu.reg_write(UC_X86_REG_RAX, result)

    def prepare(self, json_fixtures=True):
        self.verify()
        self.items, self.records, self.locations = {}, {}, {}
        self.exported = []
        json_calls = (BASE + 0x12AE0, BASE + 0xA660) if json_fixtures else ()
        for addr in (*json_calls, 0x141365800, 0x141365820, 0x1423E72F3,
                     0x1423E72FF, 0x140566F40, 0x140569690, 0x14054B340, 0x14054B490,
                     *STREAM_BOUNDARIES):
            self.cpu.mem_write(addr, b"\xc3")
            self.cpu.hook_add(UC_HOOK_CODE, self.stub, begin=addr, end=addr)
        self.container, self.synced, self.binder, assets = (self.allocate(4096) for _ in range(4))
        self.put(0x144669000, self.container)
        self.put(self.container, 0x143652890)
        self.put(0x14464C1F0, self.synced)
        self.put(0x14464C1E8, self.allocate(4096))
        self.put(0x14464C218, self.allocate(4096))
        self.put(self.binder + 16, assets)
        self.fields = re.findall(r'FIELD\("(\w+)", "\w*", (\w+)\)', Path(__file__).with_name("host_rules.c").read_text())
        assert len(dict(self.fields)) == 49
        catalog = Path(__file__).resolve().parents[2] / "src/TongaPilot.Core/ServerSettingsCatalog.cs"
        native_keys = set(re.findall(r'new\("GameSettings\.(\w+)"', catalog.read_text(encoding="utf-8-sig")))
        assert native_keys == {name for name, _ in self.fields}, "C and C# field catalogs differ"
        trees = {BOOL: [], FLOAT: []}
        for name, kind in self.fields:
            number = kind in ("PERCENT", "FACTOR")
            ptr = self.string(name)
            record = self.records[name] = self.allocate(256)
            self.put(record + 32, ptr)
            self.put(record + 40, ptr + len(name))
            self.put(record + 0x88, 1 if number else 3, "<I")
            tree = FLOAT if number else BOOL
            node = self.allocate(64)
            trees[tree].append((name, node))
            self.put(node + 32, self.string("GameSettings." + name))
            self.locations[name] = node + 40
            if name in (MELEE, ASSAULT):
                asset = self.allocate(64)
                self.put(assets + (0x50 if name == MELEE else 0x20), asset)
                self.put(asset + 24, ptr)
        self.put(self.container + 0x50, self.tree(sorted(self.records.items())))
        for root, entries in trees.items():
            self.put(root + 24, self.tree(sorted(entries)))
        self.put(self.synced + 0xE6, 0x0101, "<H")

    def send(self, enabled, command="server", missing=None, invalid=None, disabled=()):
        source = self.allocate(16)
        self.put(source, 1)
        cmd = self.child(source, "command")
        self.put(cmd, 3)
        name = self.string(command)
        self.put(name + 16, len(command))
        self.put(name + 24, 15)
        self.put(cmd + 8, name)
        rules = self.child(source, "m_TPRulesV1")
        self.put(rules, 1)
        for key, kind in self.fields:
            if key == missing:
                continue
            item = self.child(rules, "GameSettings." + key)
            value = 450 if kind == "PERCENT" else 180 if kind == "FACTOR" else int(enabled and key not in disabled)
            self.put(item, 7 if kind == "PERCENT" else 6 if kind == "FACTOR" else 4)
            self.put(item + 8, 800 if key == invalid else value, "<d" if kind == "PERCENT" else "<Q")
        call = {"server": 0x1B487, "client": 0x1B442, "serversettings": 0x1B4E4}[command]
        self.call(self.entry(call), self.allocate(16), source)

    def bind(self, caller=INIT):
        self.call(0x1409E3BA0, self.binder, stop=caller)
        assert self.get(self.synced + 0xE6, "<H") == 0x0101
        return self.get(self.synced + 0xE9, "<B")

    def receive(self, server):
        batch = self.allocate(64)
        self.put(batch + 16, batch + 8)  # empty native input
        self.call(0x1409D9DA0, self.container, batch, stop=0x140DCFD82 if server else 0x140AF0AE9)
        return self.get(self.locations[MELEE], "<B")

    def readback(self):
        root = self.allocate(16)
        self.call(self.entry(0x277382), self.allocate(16), root)
        official = self.child(self.child(root, "settings"), "official")
        return {(group, name): self.get(item + 8) for (parent, group), category in self.items.items()
                if parent == official for (owner, name), item in self.items.items() if owner == category}

    def run(self):
        self.prepare()
        self.check_export()
        self.send(False, "client")
        self.put(self.locations[MELEE], 0, "<B")
        self.send(True, "serversettings")
        assert self.receive(True) == 0 and self.bind(REFRESH) == 0
        self.send(True)
        assert self.bind(CLIENT) == 0
        assert self.bind() == 1
        for name, kind in self.fields:
            value = self.locations[name]
            if kind in ("PERCENT", "FACTOR"):
                assert abs(self.get(value, "<f") - (450 if kind == "PERCENT" else 1.8)) < 0.00001, name
            else:
                assert self.get(value, "<B") == 1, name
            label = self.get(self.records[name] + 0x68)
            assert bytes(self.cpu.mem_read(label, 11)) == b"Tonga-Pilot"
        self.put(self.locations[MELEE], 0)
        assert self.receive(False) == 0 and self.receive(True) == 1
        self.send(True, "serversettings", disabled=(MELEE,))
        assert self.bind(REFRESH) == 0 and self.get(self.synced + 0x110, "<B") == 1
        for key in ("Vehicle_AllowCombatAir", "Vehicle_AllowCombatLand", LAND, SEA, "Generic_EnableBuildTools"):
            assert self.get(self.locations[key], "<B") == 1, key
        self.send(True, "serversettings", disabled=("Generic_EnableBuildTools", "Vehicle_AllowCombatAir"))
        assert self.bind(REFRESH) == 1
        assert self.get(self.locations["Generic_EnableBuildTools"], "<B") == 0
        assert self.get(self.locations["Vehicle_AllowCombatAir"], "<B") == 0
        assert self.get(self.locations["Vehicle_AllowCombatLand"], "<B") == 1
        self.send(True, "serversettings")
        assert self.receive(True) == 1 and self.bind(REFRESH) == 1
        self.send(False)
        assert self.bind() == 0
        assert self.get(self.synced + 0x110, "<B") == 0
        self.put(self.locations[MELEE], 1)
        assert self.bind() == 1  # consumed, no replay
        for kwargs in (dict(command="client"), dict(missing=ASSAULT), dict(invalid="Generic_RoundTimeLimit")):
            self.send(False)
            self.send(False, **kwargs)
            assert self.bind() == 1 and self.bind(REFRESH) == 1 and self.receive(True) == 1
        self.send(False)
        self.put(0x144669000, 0)
        assert self.bind() == 1
        self.put(0x144669000, self.container)
        assert self.bind() == 1
        self.send(True)
        assert self.bind() == 1 and self.get(self.synced + 0x110, "<B") == 1
        values = self.readback()
        assert len(values) == 49 and values["vehicles", LAND] == values["vehicles", SEA] == 1
        self.put(self.locations[SEA], 0)
        values = self.readback()
        assert len(values) == 49 and values["vehicles", LAND] == 1 and values["vehicles", SEA] == 0
        self.put(self.locations[LAND], 0)
        assert self.readback()["vehicles", LAND] == self.readback()["vehicles", SEA] == 0
        # Every flag must change only its own node. Export and readback use the
        # same native key, including the two gadget masters and both transports.
        groups = dict(re.findall(r'FIELD\("(\w+)", "(\w+)"', Path(__file__).with_name("host_rules.c").read_text()))
        for disabled, kind in self.fields:
            if kind in ("PERCENT", "FACTOR"):
                continue
            self.send(True, "serversettings", disabled=(disabled,))
            batch = self.export(REFRESH_EXPORT)
            self.bind(REFRESH)
            values = self.readback()
            for name, field_kind in self.fields:
                if field_kind not in ("PERCENT", "FACTOR"):
                    expected = int(name != disabled)
                    assert self.get(self.locations[name], "<B") == expected, (disabled, name)
                    assert values[groups[name], name] == batch[name] == expected, (disabled, name)
        self.put(BOOL + 24, 0)
        values = self.readback()
        assert len(values) == 5 and ("vehicles", LAND) not in values and ("weapons", MELEE) not in values
        print("PASS host initialization, 49 overrides, 44 independent flags, native binding, client isolation, reset, strict readback")

    def export(self, caller):
        # Execute the native serializer and getters with a synthetic layout
        # and capture typed values at the bit-stream boundary.
        layout = self.allocate(32)
        entries = self.allocate(4 + 8 * len(self.fields)) + 4
        self.put(layout, entries)
        self.put(layout + 8, 32 * len(self.fields), "<I")
        self.put(entries - 4, len(self.fields), "<I")
        for i, (key, kind) in enumerate(self.fields):
            descriptor = self.allocate(64)
            self.put(entries + 8 * i, descriptor)
            self.put(descriptor + 0x18, self.string(key))
            self.put(descriptor + 0x20, 1 if kind in ("PERCENT", "FACTOR") else 3, "<I")
        self.exported.clear()
        self.call(0x1409E3850, layout, 0, self.allocate(8), stop=caller)
        assert len(self.exported) == len(self.fields)
        return dict(zip((key for key, _ in self.fields), self.exported))

    def check_export(self):
        restrictions = (ASSAULT, "Generic_EnableBuildTools", "Vehicle_AllowCombatAir")
        for key, kind in self.fields:
            if kind not in ("PERCENT", "FACTOR"):
                self.put(self.locations[key], 1, "<B")
        self.send(True, disabled=(MELEE,))
        assert self.export(CLIENT_EXPORT)[MELEE] == 1
        batch = self.export(INITIAL_EXPORT)
        assert batch[MELEE] == 0 and all(batch[key] == 1 for key in restrictions)
        assert batch["Vehicle_AllowCombatLand"] == batch[LAND] == batch[SEA] == 1
        assert batch["Generic_RoundTimeLimit"] == 450
        assert abs(batch["Generic_SetBulletDamageScale"] - 1.8) < 0.00001
        assert self.bind() == 0
        self.send(True, "serversettings", disabled=restrictions)
        assert self.export(CLIENT_EXPORT)[MELEE] == 0
        batch = self.export(REFRESH_EXPORT)
        assert batch[MELEE] == 1 and all(batch[key] == 0 for key in restrictions)
        assert self.bind(REFRESH) == 1
        self.put(self.locations[MELEE], 0, "<B")
        assert self.export(REFRESH_EXPORT)[MELEE] == 0
        self.send(False)
        self.send(False, "client")
        for caller in (INITIAL_EXPORT, REFRESH_EXPORT):
            assert self.export(caller)["Vehicle_AllowCombatLand"] == 1
        self.send(False)
        self.send(True, "serversettings")
        assert self.export(INITIAL_EXPORT)[MELEE] == 1
        self.put(self.locations[MELEE], 0, "<B")
        self.send(True, "serversettings")
        assert self.export(INITIAL_EXPORT)[MELEE] == 0
        assert self.export(REFRESH_EXPORT)[MELEE] == 1
        print("PASS native serialization before binding, refresh, client isolation and replacement")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--game-snapshot", type=Path, required=True)
    parser.add_argument("--runtime", type=Path, default=RUNTIME)
    args = parser.parse_args()
    game = args.game_snapshot.read_bytes()
    if hashlib.sha256(game).hexdigest().upper() != SNAPSHOT_SHA256:
        raise ValueError("Unrecognized snapshot")
    Host(game, args.runtime.read_bytes()).run()
