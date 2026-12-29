# -*- coding: utf-8 -*-
"""
Build the distribution zip. / 配布物（zip）を作る。

    dotnet build BachiBittan.sln -c Release
    python tools/make_release.py

The zip is laid out so that its contents can be copied straight into the game folder:
zip の中は、解凍した中身をゲームのフォルダへそのままコピーすれば正しい場所に入る並び:

  BepInEx/plugins/HS2_BachiBittan/HS2_BachiBittan.dll
  BepInEx/plugins/HS2_BachiBittan/HS2_BachiBittan.xml
  README_BachiBittan.md / LICENSE   (no need to copy these / これはコピー不要)

The version comes from PLUGIN_VERSION in the source. AssemblyInfo.cs, README.md and CHANGELOG.md must match it.
Output goes to release/ (not tracked by Git).
版数はソースの PLUGIN_VERSION から取り、AssemblyInfo.cs・README.md・CHANGELOG.md と一致することを確かめる。
出力は release/（Git には入れない）。
"""
import hashlib
import os
import re
import zipfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SRC = os.path.join(ROOT, 'BachiBittan')
OUT = os.path.join(SRC, 'bin', 'Release')
NAME = 'BachiBittan'
FOLDER = 'HS2_BachiBittan'


def find(path, pattern):
    m = re.search(pattern, open(path, encoding='utf-8-sig').read())
    assert m, 'version not found in %s' % path
    return m.group(1)


readme = os.path.join(ROOT, 'README.md')
version = find(os.path.join(SRC, 'BachiBittanPlugin.cs'), r'PLUGIN_VERSION\s*=\s*"([\d.]+)"')
for label, path, pattern in [
    ('AssemblyVersion', os.path.join(SRC, 'Properties', 'AssemblyInfo.cs'), r'AssemblyVersion\("([\d.]+)"\)'),
    ('AssemblyFileVersion', os.path.join(SRC, 'Properties', 'AssemblyInfo.cs'), r'AssemblyFileVersion\("([\d.]+)"\)'),
    ('README (English)', readme, r'> \*\*Version ([\d.]+)'),
    ('README (日本語)', readme, r'> \*\*v([\d.]+)'),
    ('CHANGELOG', os.path.join(ROOT, 'CHANGELOG.md'), r'## v([\d.]+)'),
]:
    found = find(path, pattern)
    assert found == version, 'PLUGIN_VERSION %s != %s %s' % (version, label, found)

dll = os.path.join(OUT, FOLDER + '.dll')
xml = os.path.join(OUT, FOLDER + '.xml')
assert os.path.isfile(dll), 'build first: dotnet build BachiBittan.sln -c Release'

# The DLL must be newer than the sources, or the zip would carry an old build.
# ソースより古い DLL を配らない。
newest = max(os.path.getmtime(os.path.join(SRC, f)) for f in os.listdir(SRC) if f.endswith('.cs'))
assert os.path.getmtime(dll) >= newest, 'the DLL is older than the sources; build again'
assert open(xml, 'rb').read() == open(os.path.join(SRC, FOLDER + '.xml'), 'rb').read(), 'the XML is stale; build again'

# The DLL must not carry the build machine's folder layout (see DebugType=none in the csproj).
# 配布 DLL にビルド環境のパスが埋まっていないこと（csproj の DebugType=none）。
assert b'.pdb' not in open(dll, 'rb').read(), 'the DLL references a .pdb; keep DebugType=none'

files = [  # (path inside the zip, source file)
    ('BepInEx/plugins/%s/%s.dll' % (FOLDER, FOLDER), dll),
    ('BepInEx/plugins/%s/%s.xml' % (FOLDER, FOLDER), xml),
    ('README_%s.md' % NAME, readme),
    ('LICENSE', os.path.join(ROOT, 'LICENSE')),
]

out_dir = os.path.join(ROOT, 'release')
os.makedirs(out_dir, exist_ok=True)
out = os.path.join(out_dir, '%s_v%s.zip' % (NAME, version))

with zipfile.ZipFile(out, 'w', zipfile.ZIP_DEFLATED) as z:
    for arc, src in files:
        z.write(src, arc)
        print('%-56s %8d  %s' % (arc, os.path.getsize(src), hashlib.md5(open(src, 'rb').read()).hexdigest()[:8]))

print()
print('BachiBittan v%s' % version)
print('-> %s  (%.1f KB)' % (out, os.path.getsize(out) / 1024.0))
