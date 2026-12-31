import struct, sys, pathlib

path = pathlib.Path(sys.argv[1])
data = bytearray(path.read_bytes())

def u(i):
    return struct.unpack_from('<I', data, i)[0]

pe = u(60)
assert data[pe:pe + 4] == b'PE\0\0'
opt = pe + 24
cert = opt + (112 if data[opt + 1] == 2 else 96) + 32
assert data[opt + 1] in (1, 2) and not u(cert) and not u(cert + 4)
sections = opt + struct.unpack_from('<H', data, pe + 20)[0]
s, = [
    i for i in range(sections, sections + 40 * struct.unpack_from('<H', data, pe + 6)[0], 40)
    if data[i:i + 8] == b'.rsrc\0\0\0'
]
start = u(s + 20)
end = start + u(s + 16)
r = bytearray(data[start:end])

key = 'VS_VERSION_INFO\0'.encode('utf-16le')
i = (r.index(key) + len(key) + 3) & ~3
assert struct.unpack_from('<I', r, i)[0] == 0xFEEF04BD
# VS_FIXEDFILEINFO: dwFileVersionMS/LS and dwProductVersionMS/LS -> 2.42.10.0
struct.pack_into('<8H', r, i + 8, *([42, 2, 0, 10] * 2))

new_ver = '2.42.10'
new_val = (new_ver + '\0').encode('utf-16le')
new_val_len = len(new_ver) + 1  # UTF-16 code units including NUL

for field_name in ('FileVersion', 'ProductVersion', 'Assembly Version'):
    k_bytes = (field_name + '\0').encode('utf-16le')
    k_pos = r.index(k_bytes)
    header_pos = k_pos - 6
    w_len, w_val_len, w_type = struct.unpack_from('<3H', r, header_pos)
    assert w_type == 1, f'Unexpected wType={w_type} for {field_name}'
    val_pos = (k_pos + len(k_bytes) + 3) & ~3
    slot_bytes = (header_pos + w_len) - val_pos
    assert len(new_val) <= slot_bytes, f'{field_name} slot too small'
    struct.pack_into('<H', r, header_pos + 2, new_val_len)
    r[val_pos:val_pos + slot_bytes] = new_val + b'\x00' * (slot_bytes - len(new_val))

data[start:end] = r
path.write_bytes(data)
