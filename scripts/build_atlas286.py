"""Build and verify a local Atlas 286 PB686 BIOS without changing the source checkout."""

import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

COMMIT = '42ad5d593d7dc2a74fa07cbe92c81dc92f9d3188'
LICENSE_SHA256 = '8c5b7a9d8bf005c5dde7f82fe21309c2776f20ed9d9719e4b6eb57dbd9734f92'


def sha256(data):
    return hashlib.sha256(data).hexdigest()


def verified_image(directory):
    manifests = list(directory.glob('RELEASE-*-COMBINED.manifest.json'))
    if len(manifests) != 1:
        raise ValueError('Expected exactly one release manifest')
    manifest = json.loads(manifests[0].read_text(encoding='utf-8'))
    if (manifest['mode'] != 'release' or manifest['board'] != 'pb686'
            or manifest['commit'] != COMMIT[:7] or not manifest['clean']):
        raise ValueError('Unexpected Atlas release identity')
    images = [entry for entry in manifest['files'] if entry['role'] == 'combined']
    if len(images) != 1 or Path(images[0]['name']).name != images[0]['name']:
        raise ValueError('Invalid combined image entry')
    image = (directory / images[0]['name']).read_bytes()
    if len(image) != 65536 or images[0]['size'] != len(image) or sha256(image) != images[0]['sha256']:
        raise ValueError('Combined image size or SHA256 mismatch')
    return image


def build(checkout, nasm, output):
    checkout, nasm, output = checkout.resolve(), nasm.resolve(), output.resolve()
    if output.exists():
        raise ValueError('Output already exists; choose a new file')
    head = subprocess.check_output(['git', 'rev-parse', 'HEAD'], cwd=checkout, text=True).strip()
    license_text = subprocess.check_output(['git', 'show', f'{COMMIT}:LICENSE'], cwd=checkout)
    if head != COMMIT or sha256(license_text) != LICENSE_SHA256:
        raise ValueError('Checkout does not match the pinned Atlas release and license')
    version = subprocess.check_output([str(nasm), '-v'], text=True)
    if 'version 3.02' not in version:
        raise ValueError('Atlas release requires NASM 3.02')
    with tempfile.TemporaryDirectory(prefix='atlas286-') as temp:
        source = Path(temp) / 'source'
        subprocess.run(['git', 'clone', '--quiet', '--no-hardlinks', '--no-checkout', str(checkout), str(source)], check=True)
        subprocess.run(['git', 'checkout', '--quiet', '--detach', COMMIT], cwd=source, check=True)
        env = dict(os.environ, ATLAS_NASM=str(nasm))
        subprocess.run([sys.executable, 'tools/build.py', 'boards/pb686', '--release'], cwd=source, env=env, check=True)
        directory = source / 'build/pb686'
        subprocess.run([sys.executable, 'tools/verify-build.py', str(directory)], cwd=source, env=env, check=True)
        image = verified_image(directory)
        with output.open('xb') as stream:
            stream.write(image)
    print(f'{output} SHA256 {sha256(image)}')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--checkout', required=True, type=Path, help='local Atlas286 checkout at the pinned commit')
    parser.add_argument('--nasm', required=True, type=Path, help='NASM 3.02 executable')
    parser.add_argument('--output', required=True, type=Path, help='new local 64 KiB ROM file')
    args = parser.parse_args()
    try:
        build(args.checkout, args.nasm, args.output)
    except (OSError, ValueError, KeyError, subprocess.CalledProcessError) as error:
        parser.exit(1, f'Build failed: {error}\n')


if __name__ == '__main__':
    main()
