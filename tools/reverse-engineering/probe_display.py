import struct, re
import pe
from _paths import DATA1

DIR = DATA1

def load(name):
    return name, *pe.load(DIR + '\\' + name)

for name in ('Neutron.exe', 'OMT2.dll'):
    _, b, base, secs = load(name)
    print(f'===== {name}')
    keys = ('window', 'fullscreen', 'windowed', 'screen', '-w', '/w', 'width', 'height',
            'depth', 'mode', ' bpp', 'config', '.ini', '.cfg', 'setup', 'HKEY', 'SOFTWARE\\',
            'software\\', 'registry', 'commandline', 'command line', 'argv', 'setdisplay',
            'displaymode', 'nofullscreen', 'borderless', 'desktop')
    seen = set()
    for m in re.finditer(rb'[ -~]{3,80}', b):
        s = m.group(0).decode()
        low = s.lower()
        if any(k.lower() in low for k in keys) and s not in seen:
            seen.add(s)
            va = pe.off2va(secs, base, m.start())
            print(f'  {hex(va) if va else "?"}: {s!r}')
    print()
