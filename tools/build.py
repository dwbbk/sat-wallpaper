#!/usr/bin/env python3
"""Builds the release artifacts from app/:
  dist/stage/                    app files + files.txt (input for the Inno Setup installer)
  dist/SatWallpaper-<ver>.zip    the app zip the in-app updater downloads
  dist/latest.json               version manifest (copy it to the repo root AFTER the release exists)
Usage: python3 tools/build.py --notes "What changed"
"""
import argparse, datetime, hashlib, json, os, shutil, zipfile

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
APP = os.path.join(ROOT, 'app')
DIST = os.path.join(ROOT, 'dist')
REPO = 'dwbbk/sat-wallpaper'

ap = argparse.ArgumentParser()
ap.add_argument('--notes', default='')
args = ap.parse_args()

version = open(os.path.join(APP, 'VERSION')).read().strip()
assert version.count('.') == 2 and all(p.isdigit() for p in version.split('.')), 'bad VERSION'

shutil.rmtree(DIST, ignore_errors=True)
stage = os.path.join(DIST, 'stage')
shutil.copytree(APP, stage)

rels = []
for base, dirs, files in os.walk(stage):
    dirs.sort()
    for f in sorted(files):
        rels.append(os.path.relpath(os.path.join(base, f), stage).replace('/', '\\'))
if 'files.txt' not in rels:
    rels.append('files.txt')
rels = sorted(set(rels))
with open(os.path.join(stage, 'files.txt'), 'wb') as fh:
    fh.write(('\r\n'.join(rels) + '\r\n').encode('ascii'))

zpath = os.path.join(DIST, 'SatWallpaper-%s.zip' % version)
with zipfile.ZipFile(zpath, 'w', zipfile.ZIP_DEFLATED, compresslevel=9) as z:
    for rel in rels:
        zi = zipfile.ZipInfo(rel.replace('\\', '/'), date_time=(2026, 1, 1, 0, 0, 0))
        zi.compress_type = zipfile.ZIP_DEFLATED
        zi.external_attr = 0o644 << 16
        z.writestr(zi, open(os.path.join(stage, rel.replace('\\', os.sep)), 'rb').read())

sha = hashlib.sha256(open(zpath, 'rb').read()).hexdigest()
manifest = {
    'version': version,
    'url': 'https://github.com/%s/releases/download/v%s/SatWallpaper-%s.zip' % (REPO, version, version),
    'sha256': sha,
    'size': os.path.getsize(zpath),
    'released': datetime.date.today().isoformat(),
    'notes': args.notes,
}
with open(os.path.join(DIST, 'latest.json'), 'w', encoding='utf-8', newline='\n') as fh:
    json.dump(manifest, fh, ensure_ascii=False, indent=2); fh.write('\n')
print('version', version); print('zip', zpath, manifest['size'], 'bytes'); print('sha256', sha)
