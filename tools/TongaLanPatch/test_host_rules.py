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
from unicorn.x86_const import UC_X86_REG_RAX, UC_X86_REG_RCX, UC_X86_REG_RDX, UC_X86_REG_R8
from test_restrictions_install import Installation, RUNTIME, SNAPSHOT_SHA256

BASE, BOOL, FLOAT = 0x180000000, 0x1446690E0, 0x1446690A8
MELEE, ASSAULT = "Generic_EnableMeleeWeapons", "Generic_EnableAssaultKit"
LAND, SEA = "Vehicle_AllowTransportLand", "Vehicle_AllowTransportSea"
INIT, REFRESH, CLIENT = 0x140E319EE, 0x140E3E432, 0x140AEE4A6


class Host(Installation):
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
        cpu.reg_write(UC_X86_REG_RAX, result)

    def prepare(self):
        self.verify()
        self.items, self.records, self.locations = {}, {}, {}
        for addr in (BASE + 0x12AE0, BASE + 0xA660, 0x141365800, 0x141365820, 0x1423E72F3,
                     0x1423E72FF, 0x140566F40, 0x140569690, 0x14054B340, 0x14054B490):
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
        transport = ("vehicles", "Vehicle_AllowTransport")
        values = self.readback()
        assert len(values) == 47 and values[transport] == 1
        self.put(self.locations[SEA], 0)
        assert transport not in self.readback()
        self.put(self.locations[LAND], 0)
        assert self.readback()[transport] == 0
        self.put(BOOL + 24, 0)
        values = self.readback()
        assert len(values) == 5 and transport not in values and ("weapons", MELEE) not in values
        print("PASS host initialization, 49 overrides, native binding, client isolation, reset, strict readback")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--game-snapshot", type=Path, required=True)
    parser.add_argument("--runtime", type=Path, default=RUNTIME)
    args = parser.parse_args()
    game = args.game_snapshot.read_bytes()
    if hashlib.sha256(game).hexdigest().upper() != SNAPSHOT_SHA256:
        raise ValueError("Unrecognized snapshot")
    Host(game, args.runtime.read_bytes()).run()
