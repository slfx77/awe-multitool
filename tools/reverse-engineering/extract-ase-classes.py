"""Recover class registration arguments without interpreting animation tags as states."""

import json
import os
import re
import struct


CALL_TEX = re.compile(rb'\xff[\x90-\x97]\xf0\x00\x00\x00')
CALL_ANIM = re.compile(rb'\xff[\x90-\x97]\xd8\x00\x00\x00')


def preceding_pushes(data, off, lower_bound=0, back=32):
    """Return immediate pushes in the bounded byte window preceding a call.

    This retains the registration probe's byte-pattern scan; it is not a general
    x86 decoder. Positions are relative to the window and preserve push order.
    """
    seg = data[max(lower_bound, off - back):off]
    found = []
    j = 0
    while j < len(seg):
        if seg[j] == 0x68 and j + 5 <= len(seg):
            found.append(('i32', struct.unpack_from('<I', seg, j + 1)[0], j))
            j += 5
        elif seg[j] == 0x6A and j + 2 <= len(seg):
            found.append(('i8', seg[j + 1], j))
            j += 2
        else:
            j += 1
    return found


def animation_arguments(data, off, string_addresses, lower_bound=0):
    """Return the registered ASE name and following tag, or None without an ASE.

    The observed registration sequence pushes the ASE address before the tag
    address. Earlier string pushes may belong to the previous registration;
    they must not supply a missing tag. An unresolved tag remains None.
    """
    pushes = preceding_pushes(data, off, lower_bound)
    candidates = [push for push in pushes if push[0] == 'i32' and
                  string_addresses.get(push[1], '').lower().endswith('.ase')]
    if not candidates:
        return None
    name_push = candidates[-1]
    tags = [push for push in pushes if push[0] == 'i32' and
            push[2] > name_push[2] and string_addresses.get(push[1])]
    tag = string_addresses[tags[-1][1]] if tags else None
    return string_addresses[name_push[1]], tag


def main():
    """Read the configured executable and write the existing grouped call-site JSON."""
    import pe
    from strings import strings
    from _paths import DATA1

    exe = os.path.join(DATA1, 'Neutron.exe')
    data, base, sections = pe.load(exe)
    _, source_strings = strings(exe, 1)
    string_addresses = {0x400000 + off: value for off, value in source_strings}
    text = next(section for section in sections if section[0] == '.text')
    lo, hi = text[3], text[3] + text[4]

    textures = []
    for match in CALL_TEX.finditer(data, lo, hi):
        off = match.start()
        pushes = preceding_pushes(data, off, lo)
        candidates = [push for push in pushes if push[0] == 'i32' and
                      string_addresses.get(push[1], '').lower().endswith('.png')]
        if not candidates:
            continue
        name_push = candidates[-1]
        slots = [push for push in pushes if push[2] < name_push[2]]
        slot = slots[-1][1] if slots else None
        textures.append((pe.off2va(sections, base, off), slot,
                         string_addresses[name_push[1]]))

    animations = []
    for match in CALL_ANIM.finditer(data, lo, hi):
        off = match.start()
        arguments = animation_arguments(data, off, string_addresses, lo)
        if arguments is not None:
            name, tag = arguments
            animations.append((pe.off2va(sections, base, off), tag, name))

    textures.sort()
    animations.sort()
    print('texture sites', len(textures), 'anim sites', len(animations))

    events = sorted([(address, 'A', tag, name) for address, tag, name in animations] +
                    [(address, 'T', slot, name) for address, slot, name in textures])
    groups = []
    current = []
    last = None
    for event in events:
        if last is not None and event[0] - last > 0x400:
            groups.append(current)
            current = []
        current.append(event)
        last = event[0]
    if current:
        groups.append(current)

    output = []
    for group in groups:
        ases = [(event[2], event[3]) for event in group if event[1] == 'A']
        texs = [(event[2], event[3]) for event in group if event[1] == 'T']
        output.append(dict(va=hex(group[0][0]), textures=texs, ases=ases))
    with open(os.path.join(os.path.dirname(__file__), 'classcalls.json'), 'w') as destination:
        json.dump(output, destination, indent=1)
    for group in output:
        print(group['va'], 'TEX', group['textures'])
        print('      ASE', [f'{tag}:{name}' for tag, name in group['ases']])


if __name__ == '__main__':
    main()
