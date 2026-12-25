"""Decode already decompressed, unencrypted EBX metadata for offline inspection."""
import struct
import uuid

def field_hash(text):
    value = 5381
    for b in text.encode():
        value = (value * 33 ^ b) & 0xffffffff
    return value

class Reader:
    def __init__(self, data):
        self.data = data
        if data[:4] != b'\xce\xd1\xb2\x0f':
            raise ValueError('Expected a decompressed EBX v1 asset')
        s, length, ng, ni, ne, nu, nc, nf, names_len, strings_len, na, payload_len = struct.unpack_from('<3I6H3I', data, 4)
        self.strings = s
        self.arrays_at = s + strings_len + payload_len
        self.guid = str(uuid.UUID(bytes_le=data[40:56]))
        at = 64
        self.external = [(str(uuid.UUID(bytes_le=data[i:i + 16])), str(uuid.UUID(bytes_le=data[i + 16:i + 32]))) for i in range(at, at + ng * 32, 32)]
        at += ng * 32
        names = data[at:at + names_len].decode().split('\0')
        self.names = {field_hash(n): n for n in names}
        at += names_len
        self.fields = [struct.unpack_from('<IHHii', data, at + i * 16) for i in range(nf)]
        at += nf * 16
        self.types = [struct.unpack_from('<IIBBHHH', data, at + i * 16) for i in range(nc)]
        at += nc * 16
        reps = [struct.unpack_from('<HH', data, at + i * 4) for i in range(ni)]
        at = (at + ni * 4 + 15) & ~15
        self.arrays = [struct.unpack_from('<III', data, at + i * 12) for i in range(na)]
        at = s + strings_len
        self.instances = []
        for i, (typ, count) in enumerate(reps):
            for _ in range(count):
                alignment = self.types[typ][3] & 127
                at = (at + alignment - 1) & ~(alignment - 1)
                guid = str(uuid.UUID(bytes_le=data[at:at + 16])) if i < ne else None
                if guid:
                    at += 16
                obj = self.read_type(typ, at, True)
                obj['_guid'] = guid
                obj['_id'] = len(self.instances) + 1
                self.instances.append(obj)
                at += self.types[typ][5] - (8 if alignment == 4 else 0)

    def unpack(self, fmt, at):
        return struct.unpack_from('<' + fmt, self.data, at)[0]

    def read_type(self, index, at, instance=False):
        name, start, n, alignment, flags, size, unused = self.types[index]
        result = {'_type': self.names[name], '_offset': at}
        for field in self.fields[start:start + (n | ((alignment << 1) & 256))]:
            h, t, ref, offset, secondary = field
            key = self.names[h]
            actual = at + offset - (8 if key == '$' else 0) - (8 if instance and alignment & 127 == 4 else 0)
            v = self.read_field(t >> 4 & 31, ref, actual)
            if key == '$' and isinstance(v, dict):
                result.update({k: x for k, x in v.items() if not k.startswith('_')})
            else:
                result[key] = v
        return result

    def read_field(self, typ, ref, at):
        if typ in (0, 2):
            return self.read_type(ref, at)
        if typ == 3:
            value = self.unpack('I', at)
            if value & 0x80000000:
                return {'external': self.external[value & 0x7fffffff]}
            return {'ref': value} if value else None
        if typ == 4:
            start, count, _ = self.arrays[self.unpack('I', at)]
            field = self.fields[self.types[ref][1]]
            _, t, r, offset, _ = field
            scalar = t >> 4 & 31
            pos = self.arrays_at + start
            sizes = {3: 4, 4: 4, 7: 4, 8: 4, 9: 4, 10: 1, 11: 1, 12: 1,
                     13: 2, 14: 2, 15: 4, 16: 4, 17: 8, 18: 8, 19: 4, 20: 8, 21: 16, 22: 20, 23: 8}
            stride = self.types[r][5] if scalar in (0, 2) else sizes[scalar]
            return [self.read_field(scalar, r, pos + i * stride) for i in range(count)]
        if typ in (7, 9):
            offset = self.unpack('i', at)
            return None if offset == -1 else self.data[self.strings + offset:].split(b'\0')[0].decode('utf-8', errors='replace')
        if typ == 8:
            n = self.unpack('i', at)
            _, start, count, alignment, *_ = self.types[ref]
            for field in self.fields[start:start + (count | ((alignment << 1) & 256))]:
                if field[3] == n:
                    return self.names[field[0]]
            return n
        if typ in (21, 22):
            raw = self.data[at:at + (16 if typ == 21 else 20)]
            return str(uuid.UUID(bytes_le=raw)) if typ == 21 else raw.hex()
        formats = {10: '?', 11: 'b', 12: 'B', 13: 'h', 14: 'H', 15: 'i', 16: 'I', 17: 'q', 18: 'Q', 19: 'f', 20: 'd', 23: 'Q'}
        return self.unpack(formats[typ], at) if typ in formats else {'unknown_type': typ, 'offset': at}
