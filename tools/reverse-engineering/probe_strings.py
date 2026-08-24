import re
import pe

for name in ('Neutron.exe', 'OMT2.dll'):
    path = r'c:\Users\mmc99\source\repos\AweMultitool\Sample\Builds\Jimmy Neutron Boy Genius (2001-10-1, PC - Final)\DATA1' + '\\' + name
    b, base, secs = pe.load(path)
    print(f'===== {name}')
    keys = ('insert', 'cd-rom', 'cdrom', 'disc', 'cannot', 'failed', 'error', 'unable',
            'install', 'registry', 'software', 'fullscreen', 'display', 'resolution',
            'video mode', 'directdraw', 'direct3d', 'directx', 'requires', 'memory',
            'window', 'compatib')
    seen = set()
    for m in re.finditer(rb'[ -~]{5,100}', b):
        s = m.group(0).decode()
        low = s.lower()
        if any(k in low for k in keys) and s not in seen:
            seen.add(s)
            va = pe.off2va(secs, base, m.start())
            print(f'{va:#x} {s}' if va else f'?????? {s}')
    print()
