#!/usr/bin/env python3
# Linux-сборка шейдера — то же, что build_fx.ps1: .fx -> .fxo (fxc, fx_2_0) -> .xnb.
# fxc 32-битный и запускается через wine из Proton. Нужен префикс с нативным 32-битным
# d3dcompiler_47.dll в syswow64 (встроенный в wine не собирает fx_2_0) — путь в SOA_FX_PREFIX.
# Пример: SOA_FX_PREFIX=~/fxpfx python3 Assets/Effects/Compiler/build_fx.py Assets/Effects/ElectricField.fx
import os, struct, subprocess, sys

WINE = os.path.expanduser(os.environ.get(
    'SOA_FX_WINE', '~/.local/share/Steam/steamapps/common/Proton - Experimental/files/bin/wine'))
READER = b'Microsoft.Xna.Framework.Content.EffectReader, Microsoft.Xna.Framework.Graphics, Version=4.0.0.0, Culture=neutral, PublicKeyToken=842cf8be1de50553'


def w7(v):
    out = bytearray()
    while v >= 0x80:
        out.append((v & 0x7f) | 0x80)
        v >>= 7
    out.append(v)
    return bytes(out)


# Свои флаги fxc шейдер просит строкой «// fxc: /Op» в начале файла (первые 30 строк).
# /Op — без пре-шейдеров: FNA считает их неверно (PocketSpace.fx читал маску не той клеткой)
def extra_flags(fx):
    with open(fx, encoding='utf-8-sig') as f:
        for _, line in zip(range(30), f):
            line = line.strip()
            if line.startswith('// fxc:'):
                return line[len('// fxc:'):].split()
    return []


def build(fx):
    fx = os.path.abspath(fx)
    folder, name = os.path.dirname(fx), os.path.splitext(os.path.basename(fx))[0]
    fxc = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'fxc.exe')
    env = dict(os.environ, WINEPREFIX=os.path.expanduser(os.environ['SOA_FX_PREFIX']),
               WINEDEBUG='-all', WINEDLLOVERRIDES='d3dcompiler_47=n')
    result = subprocess.run([WINE, fxc, '/nologo', '/T', 'fx_2_0', *extra_flags(fx), '/Fo', name + '.fxo', name + '.fx'],
                            cwd=folder, env=env, capture_output=True, text=True)
    print(result.stdout + result.stderr, end='')
    if result.returncode != 0:
        sys.exit('fxc failed')

    code = open(os.path.join(folder, name + '.fxo'), 'rb').read()
    body = (w7(1) + w7(len(READER)) + READER + struct.pack('<i', 0) + w7(0) + w7(1)
            + struct.pack('<I', len(code)) + code)
    xnb = b'XNBw' + bytes([5, 0]) + struct.pack('<I', 10 + len(body)) + body
    open(os.path.join(folder, name + '.xnb'), 'wb').write(xnb)
    print(f'built {name}.xnb ({len(xnb)} bytes)')


for path in sys.argv[1:]:
    build(path)
