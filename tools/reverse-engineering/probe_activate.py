import struct
import pe
DIR = r'c:\Users\mmc99\source\repos\AweMultitool\Sample\Builds\Jimmy Neutron Boy Genius (2001-10-1, PC - Final)\DATA1'
b, base, secs = pe.load(DIR + r'\OMT2.dll')

SW = {0:'SW_HIDE',1:'SW_NORMAL',2:'SW_MINIMIZE',3:'SW_MAXIMIZE',4:'SW_NOACT',
      5:'SW_SHOW',6:'SW_MINIMIZE2',7:'SW_SHOWMINNOACT',9:'SW_RESTORE'}
WM = {0x1C:'WM_ACTIVATEAPP',0x06:'WM_ACTIVATE',0x12:'WM_QUIT',0x10:'WM_CLOSE',
      0x02:'WM_DESTROY',0x05:'WM_SIZE',0x18:'WM_SHOWWINDOW',0x0112:'WM_SYSCOMMAND',
      0x8000:'?', 0x0F:'WM_PAINT',0x214:'WM_SIZING'}

def lbl_sw(v): return SW.get(v, hex(v))
def lbl_wm(v): return WM.get(v, hex(v))

def scan(va, length, showwm=False):
    off = pe.va2off(secs, base, va); i = 0
    while i < length:
        p = off + i; op = b[p]; line = f'{va+i:08x}: '
        emit = False
        if op == 0x68:
            imm = struct.unpack_from('<I', b, p+1)[0]; line += f'push {hex(imm)}'; i += 5; emit=True
        elif op == 0x6a:
            line += f'push {b[p+1]:#x} ({lbl_sw(b[p+1])})'; i += 2; emit=True
        elif op == 0xff and b[p+1] == 0x15:
            imm = struct.unpack_from('<I', b, p+2)[0]
            nm = {0x10114234:'ShowWindow',0x10114274:'DefWindowProcA',0x10114238:'MoveWindow',
                  0x10114260:'SetWindowLongA'}.get(imm, hex(imm))
            line += f'call [{nm}]'; i += 6; emit=True
        elif op == 0xe8:
            rel = struct.unpack_from('<i', b, p+1)[0]; line += f'call {va+i+5+rel:#x}'; i += 5; emit=True
        elif op == 0x3d:  # cmp eax, imm32
            imm = struct.unpack_from('<I', b, p+1)[0]; line += f'cmp eax,{lbl_wm(imm)}'; i += 5; emit=True
        elif op == 0x83 and b[p+1] == 0xf8:  # cmp eax, imm8
            line += f'cmp eax,{lbl_wm(b[p+2])}'; i += 3; emit=True
        elif op == 0x81 and b[p+1] == 0xff:  # cmp edi, imm32
            imm = struct.unpack_from('<I', b, p+2)[0]; line += f'cmp edi,{lbl_wm(imm)}'; i += 6; emit=True
        elif op == 0x3c:  # cmp al, imm8
            line += f'cmp al,{b[p+1]:#x}'; i += 2; emit=True
        elif op in (0x74,0x75):
            rel = struct.unpack_from('<b', b, p+1)[0]; line += f'j{op:#x} {va+i+2+rel:#x}'; i += 2; emit=True
        elif op == 0x0f and b[p+1] in (0x84,0x85):
            rel = struct.unpack_from('<i', b, p+2)[0]; line += f'j {va+i+6+rel:#x}'; i += 6; emit=True
        elif op == 0xc2:
            line += f'ret {struct.unpack_from("<H",b,p+1)[0]:#x}'; i += 3; emit=True
        else:
            i += 1
        if emit: print(line)

print('==== ShowWindow sites in fullscreen-window region (0x100f3cf0..0x100f3e00)')
scan(0x100f3cf0, 0x110)
print('\n==== WndProc region around DefWindowProcA (0x100f16a0..0x100f1760)')
scan(0x100f16a0, 0xC0)
