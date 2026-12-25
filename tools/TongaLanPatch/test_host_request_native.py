"""Execute TONGA's request parser, dispatcher and host capture entirely offline.

Only CRT allocation/string boundaries and BFV fixtures are emulated. The JSON
parser, JSON lookup/copy, command dispatch and shipped host payload execute
their real machine code. No sockets or game processes are opened.
"""
import argparse
import hashlib
import json
import re
from pathlib import Path

from unicorn.x86_const import (
    UC_X86_REG_RAX, UC_X86_REG_RCX, UC_X86_REG_RDX, UC_X86_REG_R8,
    UC_X86_REG_R9, UC_X86_REG_RSP, UC_X86_REG_RIP,
)
from test_host_rules import Host, BASE, MELEE, ASSAULT, INITIAL_EXPORT, REFRESH_EXPORT
from test_restrictions_install import RUNTIME, SNAPSHOT_SHA256


class NativeJsonError(Exception):
    pass


class Request(Host):
    def cstring(self, address):
        output = bytearray()
        for i in range(16384):
            char = self.cpu.mem_read(address + i, 1)
            if not char[0]:
                return bytes(output)
            output.extend(char)
        raise AssertionError("Unterminated native string")

    def windows_api(self, cpu, address, size, data):
        name = self.imports[address]
        x, y, z, _ = (cpu.reg_read(reg) for reg in
                       (UC_X86_REG_RCX, UC_X86_REG_RDX, UC_X86_REG_R8, UC_X86_REG_R9))
        result = x
        if name in ("malloc", "_aligned_malloc"):
            result = self.allocate(x)
        elif name in ("free", "_free_base", "_aligned_free"):
            result = 0
        elif name in ("memcpy", "memmove"):
            cpu.mem_write(x, bytes(cpu.mem_read(y, z)))
        elif name == "memset":
            cpu.mem_write(x, bytes([y & 255]) * z)
        elif name == "memcmp":
            a, b = bytes(cpu.mem_read(x, z)), bytes(cpu.mem_read(y, z))
            result = (a > b) - (a < b)
        elif name == "strlen":
            result = len(self.cstring(x))
        elif name in ("strtoull", "strtoll"):
            digits = re.match(rb"[+-]?[0-9]+", self.cstring(x))[0]
            result = int(digits)
            if y:
                self.put(y, x + len(digits))
        elif name == "localeconv":
            result = self.allocate(128)
            self.put(result, self.string(b"."))
        elif name == "__std_exception_copy":
            cpu.mem_write(y, bytes(cpu.mem_read(x, 16)))
        elif name == "_CxxThrowException":
            raise NativeJsonError(self.get(x + 24, "<I"))
        elif name == "_errno":
            result = self.allocate(8)
        else:
            return super().windows_api(cpu, address, size, data)
        cpu.reg_write(UC_X86_REG_RAX, result & ((1 << 64) - 1))

    def prepare(self):
        super().prepare(json_fixtures=False)
        # Native stack probing has no observable side effect in mapped memory.
        self.map(0xF0000, 0x20000)
        self.cpu.mem_write(BASE + 0x5419C0, b"\xc3")

    def request(self, command="server", disabled=(), replacements=None, typed=False):
        rules = {"GameSettings." + key:
                 (450 if kind == "PERCENT" else 180 if kind == "FACTOR" else key not in disabled)
                 for key, kind in self.fields}
        if not typed:
            rules = {key: str(int(value)) for key, value in rules.items()}
        if replacements:
            rules.update(replacements)
        request = {"command": command, "m_ServerName": "Offline test",
                   "m_Level": "Levels/MP/MP_Rotterdam/MP_Rotterdam", "m_Mode": "Conquest0",
                   "m_MaxClientCount": "64", "m_TicketCountScale": "180",
                   "m_RoundTimeLimit": "450", "m_IsSpectator": "0", "m_UseProxy": "0",
                   "m_Tickrate": "1", "m_DisablePreRound": "1", "m_Password": "",
                   "m_TPRulesV1": rules}
        if command == "serversettings":
            request["m_Value"] = "GameSettings.Generic_EnableMeleeWeapons 0"
        raw = json.dumps(request, ensure_ascii=False, separators=(",", ":")).encode()
        pointer = self.string(raw)
        stop = BASE + (0x17520 if command == "serversettings" else 0x2020)
        stack = 0x100FF8
        self.put(stack, 0x101000)
        self.cpu.reg_write(UC_X86_REG_RSP, stack)
        self.cpu.reg_write(UC_X86_REG_RCX, self.allocate(128))
        self.cpu.reg_write(UC_X86_REG_RDX, pointer)
        # Stop at the original command handler, after real JSON capture. This
        # is a mid-function checkpoint, so a normal returned-stack test is inapplicable.
        self.cpu.emu_start(BASE + 0x1AD80, stop, count=10000000)
        assert self.cpu.reg_read(UC_X86_REG_RIP) == stop, "native dispatch did not reach handler"

    def run_requests(self):
        self.prepare()
        try:
            self.request(disabled=(MELEE,), typed=True)
            raise AssertionError("Old typed false request did not reproduce the crash")
        except NativeJsonError as error:
            assert error.args == (101,), "unexpected native parser exception"
        print("PASS old typed false reproduces native parse_error.101 before host capture")
        self.request(disabled=(MELEE,))
        batch = self.export(INITIAL_EXPORT)
        assert batch[MELEE] == 0 and batch[ASSAULT] == 1
        assert batch["Vehicle_AllowCombatLand"] == batch["Vehicle_AllowCombatAir"] == 1
        assert self.bind() == 0
        print("PASS string snapshot reaches native host dispatch, serialization and binding")
        self.request(command="serversettings", disabled=(ASSAULT, "Generic_EnableBuildTools"))
        batch = self.export(REFRESH_EXPORT)
        assert batch[MELEE] == 1 and batch[ASSAULT] == batch["Generic_EnableBuildTools"] == 0
        for name, kind in self.fields:
            if kind in ("FACTOR", "PERCENT"):
                assert abs(batch[name] - (450 if kind == "PERCENT" else 1.8)) < 0.00001
        print("PASS native update dispatch preserves flags and percentage units")
        self.request(disabled=tuple(key for key, kind in self.fields if kind not in ("FACTOR", "PERCENT")))
        batch = self.export(INITIAL_EXPORT)
        assert all(batch[key] == 0 for key, kind in self.fields if kind not in ("FACTOR", "PERCENT"))
        self.request(command="client")
        assert self.bind() == 0
        print("PASS all 44 disabled flags parse as strings, client join clears staged rules")
        for value in ("-1", "2", "", "false", "1.0", "1000", " 0"):
            self.request(replacements={"GameSettings." + MELEE: value})
            assert self.bind() == 0, "invalid flag was applied"
        for key, value in (("Generic_TicketCountScale", "301"), ("Generic_RoundTimeLimit", "501")):
            self.request(replacements={"GameSettings." + key: value})
            assert self.bind() == 0, "out of range number was applied"
        self.request(replacements={"GameSettings.Generic_TicketCountScale": "0",
                                   "GameSettings.Generic_RoundTimeLimit": "500"})
        batch = self.export(INITIAL_EXPORT)
        assert batch["Generic_TicketCountScale"] == 0 and batch["Generic_RoundTimeLimit"] == 500
        print("PASS string validation rejects invalid flags and ranges, accepts numeric boundaries")
        for name, kind in self.fields:
            if kind not in ("FACTOR", "PERCENT"):
                continue
            for value in (0, 1, 500 if kind == "PERCENT" else 300):
                self.request(replacements={"GameSettings." + name: str(value)})
                batch = self.export(INITIAL_EXPORT)
                for other, other_kind in self.fields:
                    expected = value if other == name else 450 if other_kind == "PERCENT" else 180
                    if other_kind in ("FACTOR", "PERCENT"):
                        expected = expected if other_kind == "PERCENT" else expected / 100
                        assert abs(batch[other] - expected) < 0.00001, (name, value, other)
                assert batch[MELEE] == batch[ASSAULT] == 1
        print("PASS all five native numeric fields independently accept zero, one and maximum percentages")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--game-snapshot", type=Path, required=True)
    parser.add_argument("--runtime", type=Path, default=RUNTIME)
    args = parser.parse_args()
    game = args.game_snapshot.read_bytes()
    if hashlib.sha256(game).hexdigest().upper() != SNAPSHOT_SHA256:
        parser.error("Expected the verified BFV 3635338 offline snapshot")
    Request(game, args.runtime.read_bytes()).run_requests()
