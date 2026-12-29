#!/usr/bin/env python3
"""Готовит версию для людей: из SoADev делает рядом папку SoA.

  python3 Dev/Release/release.py              собрать папку ModSources/SoA заново
  python3 Dev/Release/release.py --out ПАПКА  в другое место (папка должна называться SoA)

Мод автора зовётся SoADev, мод для людей — SoA: имя мода tModLoader берёт из имени папки и пространства имён.
В копии нет Dev/ и комментариев, имя SoADev заменено на SoA, значок и название — обычные.
Перед заменой копия проверяется пробной сборкой, прежняя папка SoA уезжает в ~/.cache/soa-release.
"""
import argparse
import importlib.util
import os
import re
import shutil
import subprocess
import sys
import tempfile
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
DEV, PLAYERS = 'SoADev', 'SoA'
SKIP = ('Dev/', '.claude/', '.vscode/')
TEXT = {'.cs', '.hjson', '.json', '.sln', '.csproj', '.txt', '.md'}
DEV_NAME = re.compile(rf'(?<![A-Za-z0-9_]){DEV}(?![A-Za-z0-9_])')
BACKUPS = Path.home() / '.cache' / 'soa-release'


def stripper():
    path = ROOT / 'Docs' / 'tools' / 'strip_comments.py'
    if not path.is_file():
        sys.exit(f'Нет скрипта, который убирает комментарии: {path}')
    spec = importlib.util.spec_from_file_location('strip_comments', path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def build_copy(out):
    tool = stripper()
    for rel in tool.project_files():
        name = rel.as_posix()
        if name.startswith(SKIP):
            continue
        source = ROOT / rel
        data = source.read_bytes()
        stripped = tool.strip(rel, data)
        data = data if stripped is None else stripped
        if rel.suffix in TEXT:
            data = DEV_NAME.sub(PLAYERS, data.decode('utf-8')).encode('utf-8')
        if name == 'build.txt':
            data = re.sub(rb'(?m)^(displayName = .*?) DEV[ \t]*$', rb'\1', data)
        target = out / DEV_NAME.sub(PLAYERS, name)
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_bytes(data)
        # Дата прежняя: иначе шейдеры покажутся новее своих .fxc и пересоберутся
        stat = source.stat()
        os.utime(target, ns=(stat.st_atime_ns, stat.st_mtime_ns))
    shutil.copy2(ROOT / 'Dev' / 'Release' / 'icon.png', out / 'icon.png')


def tml_folder():
    if 'TML' in os.environ:
        return Path(os.environ['TML'])
    targets = (ROOT.parent / 'tModLoader.targets').read_text()
    return Path(re.search(r'Project="([^"]+)"', targets).group(1)).parent


def check(copy):
    left = [p for p in copy.rglob('*') if p.is_file() and p.suffix in TEXT and DEV_NAME.search(p.read_text('utf-8-sig'))]
    if left or (copy / 'Dev').exists():
        sys.exit('В копии осталось имя версии автора:\n' + '\n'.join(f'  {p.relative_to(copy)}' for p in left))
    tml = tml_folder()
    dotnet = next((str(p) for p in (tml / 'dotnet' / 'dotnet', tml / 'dotnet' / 'dotnet.exe') if p.is_file()), 'dotnet')
    save = copy.parent / 'save'
    result = subprocess.run([dotnet, 'tModLoader.dll', '-server', '-build', str(copy), '-tmlsavedirectory', str(save)],
                            cwd=tml, capture_output=True, text=True)
    built = save / 'Mods' / f'{PLAYERS}.tmod'
    if result.returncode != 0 or not built.is_file():
        sys.exit('Версия для людей не собирается, папка SoA не тронута:\n' + (result.stdout + result.stderr)[-3000:])
    shutil.rmtree(copy / 'compile_temp', ignore_errors=True)
    return built.stat().st_size


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('--out', type=Path, default=ROOT.parent / PLAYERS, metavar='ПАПКА')
    out = parser.parse_args().out.expanduser().absolute()
    if out.name != PLAYERS:
        sys.exit(f'Папка должна называться {PLAYERS}: из её имени берётся имя мода.')
    if out.is_symlink() or (out / '.git').exists():
        sys.exit(f'{out} — ссылка или репозиторий, а не копия для людей. Не трогаю.')

    with tempfile.TemporaryDirectory(prefix='soa-release-') as temp:
        copy = Path(temp) / PLAYERS
        copy.mkdir()
        build_copy(copy)
        size = check(copy)
        if out.exists():
            backup = BACKUPS / time.strftime('%Y-%m-%d_%H-%M-%S')
            backup.parent.mkdir(parents=True, exist_ok=True)
            shutil.move(out, backup)
            print(f'Прежняя папка: {backup}')
        shutil.copytree(copy, out)

    version = re.search(r'(?m)^version = (.+)$', (out / 'build.txt').read_text('utf-8')).group(1)
    print(f'Готово: {out}, версия {version}, {size / 1e6:.0f} МБ, без Dev/ и комментариев')
    print('Дальше в игре: исходники модов → SoA → собрать, проверить и опубликовать. Правки вноси только в SoADev.')


if __name__ == '__main__':
    main()
