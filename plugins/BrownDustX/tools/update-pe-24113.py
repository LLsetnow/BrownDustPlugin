import struct,sys,pathlib
path=pathlib.Path(sys.argv[1])
data=bytearray(path.read_bytes())
def u(i): return struct.unpack_from('<I',data,i)[0]
pe=u(60)
assert data[pe:pe+4]==b'PE\0\0'
opt=pe+24
cert=opt+(112 if data[opt+1]==2 else 96)+32
assert data[opt+1] in (1,2) and not u(cert) and not u(cert+4)
sections=opt+struct.unpack_from('<H',data,pe+20)[0]
s,=[i for i in range(sections,sections+40*struct.unpack_from('<H',data,pe+6)[0],40) if data[i:i+8]==b'.rsrc\0\0\0']
start=u(s+20)
end=start+u(s+16)
r=data[start:end]
key='VS_VERSION_INFO\0'.encode('utf-16le')
i=(r.index(key)+len(key)+3)&~3
assert struct.unpack_from('<I',r,i)[0]==0xFEEF04BD
struct.pack_into('<8H',r,i+8,*([41,2,1,13]*2))
old='2.41.12.1'.encode('utf-16le')
assert r.count(old)==2
data[start:end]=r.replace(old,'2.41.13.1'.encode('utf-16le'))
path.write_bytes(data)
