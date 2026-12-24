#!/usr/bin/env python3
# Linux-сборка шейдеров — то же, что build_fx.ps1: .fx -> .fxc (fxc, fx_2_0), его tML грузит сам (FxcReader).
# fxc 32-битный и запускается через wine из Proton. Нужен префикс с нативным 32-битным
# d3dcompiler_47.dll в syswow64 (встроенный в wine не собирает fx_2_0) — путь в SOA_FX_PREFIX.
# Файлов можно дать сколько угодно, собираются параллельно.
# Пример: SOA_FX_PREFIX=~/.cache/soa-fxc/pfx python3 Assets/Effects/Compiler/build_fx.py Assets/Effects/ElectricField.fx
import os, subprocess, sys
from concurrent.futures import ThreadPoolExecutor

WINE = os.path.expanduser(os.environ.get(
    'SOA_FX_WINE', '~/.local/share/Steam/steamapps/common/Proton - Experimental/files/bin/wine'))
FXC = os.path.join(os.path.dirname(os.path.abspath(__file__)), 'fxc.exe')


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
    env = dict(os.environ, WINEPREFIX=os.path.expanduser(os.environ['SOA_FX_PREFIX']),
               WINEDEBUG='-all', WINEDLLOVERRIDES='d3dcompiler_47=n')
    result = subprocess.run([WINE, FXC, '/nologo', '/T', 'fx_2_0', *extra_flags(fx), '/Fo', name + '.fxc', name + '.fx'],
                            cwd=folder, env=env, capture_output=True, text=True, errors='replace')
    if result.returncode != 0:
        return False, f'{name}.fx: fxc failed\n{result.stdout}{result.stderr}'
    return True, f'built {name}.fxc ({os.path.getsize(os.path.join(folder, name + ".fxc"))} bytes)'


if __name__ == '__main__':
    ok = True
    with ThreadPoolExecutor(min(8, os.cpu_count() or 1)) as pool:
        for done, text in pool.map(build, sys.argv[1:]):
            print(text, flush=True)
            ok &= done
    sys.exit(0 if ok else 1)
