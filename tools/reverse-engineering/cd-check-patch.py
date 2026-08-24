import pe

DIR = r'c:\Users\mmc99\source\repos\AweMultitool\Sample\Builds\Jimmy Neutron Boy Genius (2001-10-1, PC - Final)\DATA1'

# The media-presence routine reports the disc as present and returns at once:
#   b0 01   mov al, 1
#   c3      ret
# replacing the prologue `83 ec 28` (sub esp,0x28). Everything after is unreachable.
NEW = bytes.fromhex('b00 1c3'.replace(' ', '')) if False else bytes([0xB0, 0x01, 0xC3])
EXPECT = bytes([0x83, 0xEC, 0x28])

TARGETS = [('Neutron.exe', 0x45E860), ('NeutronSW.exe', 0x45E920)]

for name, va in TARGETS:
    path = DIR + '\\' + name
    data = bytearray(open(path, 'rb').read())
    b, base, secs = pe.load(path)
    off = pe.va2off(secs, base, va)
    cur = bytes(data[off:off + 3])
    print(f'{name} @ {va:#x} (file {off:#x}): current {cur.hex(" ")}', end='  ')
    if cur == NEW:
        print('already applied, skipping')
        continue
    assert cur == EXPECT, f'unexpected bytes {cur.hex()} (expected {EXPECT.hex()})'
    data[off:off + 3] = NEW
    open(path, 'wb').write(data)
    print(f'-> {NEW.hex(" ")}  written')

# re-read to confirm
print('\nverification:')
for name, va in TARGETS:
    path = DIR + '\\' + name
    b, base, secs = pe.load(path)
    off = pe.va2off(secs, base, va)
    print(f'  {name} @ {va:#x}: {bytes(b[off:off+6]).hex(" ")}')
