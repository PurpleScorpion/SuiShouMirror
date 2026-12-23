"""Build a standalone corresponding-source companion. Never execute downloaded code."""
import argparse
import hashlib
import io
import os
from pathlib import Path
import re
import tempfile
from urllib.request import urlopen
import zipfile

ROOT = Path(__file__).resolve().parent
SCRCPY = 'https://codeload.github.com/Genymobile/scrcpy/zip/refs/tags/v5.1'
UPSTREAM = '50c1ba18bacfb820315e3d16da8988b2aca049836100bb79bda64f588e022af9'
DEPS = 'scrcpy-5.1/app/deps/'
SOURCES = {
    'ffmpeg-9.1.tar.xz': ('https://ffmpeg.org/releases/ffmpeg-9.1.tar.xz',
                          '1a4d394ae63d190a526cd052eb4415c156b5c5e2df37efab41a7de0b8fde2433'),
    'libusb-1.0.30.tar.gz': ('https://github.com/libusb/libusb/archive/refs/tags/v1.0.30.tar.gz',
                             '2ae28adb0bb9558c86135c4e1c11b320b0805461e207a64a6e520a114094bf07'),
    'dav1d-1.5.5.tar.xz': ('https://downloads.videolan.org/pub/videolan/dav1d/1.5.5/dav1d-1.5.5.tar.xz',
                           'ca96b1d0ba3f01f55de7231d775892b64994ba061aaeeaaa4f662a390b3abf9e'),
    'zlib-1.3.1.tar.gz': ('https://zlib.net/fossils/zlib-1.3.1.tar.gz',
                          '9a93b2b7dfdac77ceba5a558a580e74667dd6fede4585b91eefb60f03b72df23'),
}
# Files extracted unmodified from the pinned v5.1 source archive.
SCRIPTS = {
    'scrcpy-5.1/LICENSE': '01c12035bf35af37241298dc7ad538eb2a07e5c940437bc6876feeaa9d1951d0',
    'scrcpy-5.1/app/deps/_init': '6fe4213c64d2b679eda978d1d446c97803c88cd106e13cef82d7e66793984669',
    'scrcpy-5.1/app/deps/ffmpeg.sh': '7b20c6fb1e73dac2b6aeefb53dd43bc7d92b10325e96689ecc9715ad9139737e',
    'scrcpy-5.1/app/deps/libusb.sh': '7593eff2d9c86311b0db2760c21d92316bd0c4da95326ad9c0a02fd70c53fd73',
    'scrcpy-5.1/app/deps/dav1d.sh': 'a98106c66db6a09323123d3e16a97d6fb6c26356615a636b12f1dab11c7edca7',
}


def sha(data):
    return hashlib.sha256(data).hexdigest()


def fetch(cache, name, url, checksum):
    path = cache / name
    if path.is_file():
        payload = path.read_bytes()
    else:
        with urlopen(url, timeout=100) as response:
            if not response.geturl().startswith('https://'):
                raise ValueError('Insecure redirect for ' + name)
            payload = response.read(32 * 1024 * 1024)
    if sha(payload) != checksum:
        raise ValueError('Unexpected upstream hash for ' + name)
    if not path.is_file():
        path.write_bytes(payload)
    return payload


def asset(tag):
    return 'SuiShouMirror-' + tag + '-third-party-sources.zip'


def local_files(tag):
    if not re.fullmatch(r'v[0-9]+\.[0-9]+\.[0-9]+', tag):
        raise ValueError('Expected vX.Y.Z')
    files = {
        'README.md': (ROOT / 'docs' / 'third-party-sources.md').read_bytes(),
        'NOTICES.txt': (ROOT / 'packaging' / '许可与第三方声明.txt').read_bytes(),
        'VERSION.txt': ('SuiShouMirror ' + tag + '\n').encode(),
    }
    hashes = expected_files()
    hashes.update({name: sha(content) for name, content in files.items()})
    files['SHA256SUMS'] = ''.join(f'{digest}  {name}\n' for name, digest in sorted(hashes.items())).encode()
    return files


def expected_files():
    hashes = {DEPS + 'work/sources/' + name: pin for name, (_, pin) in SOURCES.items()}
    hashes.update(SCRIPTS)
    return hashes


def manifest(tag):
    hashes = expected_files()
    hashes.update({name: sha(data) for name, data in local_files(tag).items()})
    return hashes


def verify(payload, expected):
    with zipfile.ZipFile(io.BytesIO(payload)) as package:
        names = package.namelist()
        if len(names) != len(expected) or set(names) != set(expected):
            raise ValueError('Missing, duplicate or unexpected source package entries')
        for member in package.infolist():
            if member.file_size > 32 * 1024 * 1024 or sha(package.read(member)) != expected[member.filename]:
                raise ValueError('Invalid source package member ' + member.filename)


def build(root, tag):
    cache = root / 'source-cache'
    cache.mkdir(parents=True, exist_ok=True)
    files = local_files(tag)
    archive = fetch(cache, 'scrcpy-source.zip', SCRCPY, UPSTREAM)
    with zipfile.ZipFile(io.BytesIO(archive)) as z:
        for name in SCRIPTS:
            files[name] = z.read(name)
    for name, (url, digest) in SOURCES.items():
        files[DEPS + 'work/sources/' + name] = fetch(cache, name, url, digest)
    dest = root / asset(tag)
    with tempfile.TemporaryDirectory(dir=root) as folder:
        temp = Path(folder) / dest.name
        with zipfile.ZipFile(temp, 'w') as z:
            for name, data in sorted(files.items()):
                item = zipfile.ZipInfo(name, (2000, 1, 1, 0, 0, 0))
                item.create_system = 3
                item.external_attr = (0o100755 if name.endswith('.sh') else 0o100644) << 16
                method = zipfile.ZIP_STORED if '.tar.' in name else zipfile.ZIP_DEFLATED
                z.writestr(item, data, compress_type=method)
        verify(temp.read_bytes(), manifest(tag))
        os.replace(temp, dest)
    return dest


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('cache', type=Path)
    parser.add_argument('tag')
    args = parser.parse_args()
    print(build(args.cache, args.tag))
