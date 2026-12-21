"""Publish one verified Windows ZIP and a matching release on both hosts."""
import argparse
import base64
from getpass import getpass
import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import time
from urllib import request, error
import uuid
import zipfile

GH = 'PurpleScorpion/SuiShouMirror'
GE = 'fishsweet/SuiShouMirror'
ROOT = Path(__file__).resolve().parent
API = 'https://gitee.com/api/v5/repos/' + GE
GIT = 'https://gitee.com/' + GE + '.git'


def require(ok, message):
    if not ok:
        raise SystemExit(message)


def run(*args, env=None):
    return subprocess.check_output(args, cwd=ROOT, env=env).decode('utf-8').strip()


def sha(data):
    return hashlib.sha256(data).hexdigest()


class NoRedirect(request.HTTPRedirectHandler):
    def redirect_request(self, *args):
        return None


def gitee(path, token=None, data=None, mime='application/json'):
    headers = {'User-Agent': 'SuiShouMirror-Publisher', 'Content-Type': mime}
    if token:
        headers['Authorization'] = 'token ' + token
    if isinstance(data, dict):
        data = json.dumps(data).encode()
    req = request.Request(API + path, data=data, headers=headers)
    with request.build_opener(NoRedirect).open(req, timeout=100) as response:
        return json.load(response)


def upload(release_id, name, data, token):
    boundary = uuid.uuid4().hex
    part = (f'--{boundary}\r\nContent-Disposition: form-data; name="file"; filename="{name}"'
            '\r\nContent-Type: application/zip\r\n\r\n').encode()
    form = part + data + f'\r\n--{boundary}--\r\n'.encode()
    gitee(f'/releases/{release_id}/attach_files', token, form,
          'multipart/form-data; boundary=' + boundary)


def github_release(tag):
    try:
        with request.urlopen(f'https://api.github.com/repos/{GH}/releases/tags/{tag}', timeout=20) as r:
            return json.load(r)
    except error.HTTPError as e:
        if e.code != 404:
            raise
        return None


def push(tag, token):
    refs = ['refs/heads/main:refs/heads/main', 'refs/tags/' + tag]
    # Use fixed URLs; send the token only to this Gitee repo in the child process.
    env = os.environ.copy()
    basic = base64.b64encode(('fishsweet:' + token).encode()).decode()
    env.update(GIT_TERMINAL_PROMPT='0', GIT_CONFIG_COUNT='3',
               GIT_CONFIG_KEY_0='http.' + GIT + '.extraHeader',
               GIT_CONFIG_VALUE_0='Authorization: Basic ' + basic,
               GIT_CONFIG_KEY_1='credential.helper', GIT_CONFIG_VALUE_1='',
               GIT_CONFIG_KEY_2='http.followRedirects', GIT_CONFIG_VALUE_2='false')
    run('git', 'push', GIT, *refs, env=env)
    run('git', 'push', '--atomic', 'https://github.com/' + GH + '.git', *refs)


def publish(args, token):
    tag = args.tag
    require(re.fullmatch(r'v\d+\.\d+\.\d+', tag), 'Expected vX.Y.Z')
    require(run('git', 'branch', '--show-current') == 'main' and not run('git', 'status', '--porcelain'),
            'Commit the release on a clean main branch first.')
    require(run('git', 'rev-parse', tag + '^{commit}') == run('git', 'rev-parse', 'HEAD'),
            'Tag must point to HEAD.')
    name = f'SuiShouMirror-{tag}-win-x64.zip'
    data = args.archive.read_bytes()
    digest = sha(data)
    exe = f'便携版/随手投屏 {tag}.exe'
    with zipfile.ZipFile(args.archive) as z:
        files = [i.filename.replace('\\', '/') for i in z.infolist()]
        expected = [exe, '便携版/许可与第三方声明.txt', '便携版/使用前请读.txt']
        require(sorted(files) == sorted(expected), 'Unexpected package contents.')
        for i, path in zip(z.infolist(), files):
            require(z.read(i) == (ROOT / path).read_bytes(), 'Portable folder mismatch: ' + path)
    exe_digest = sha((ROOT / exe).read_bytes())
    require(exe_digest.upper() in (ROOT / expected[-1]).read_text(encoding='utf-8'), 'EXE hash mismatch.')
    title, notes = args.notes.read_text(encoding='utf-8-sig').strip().split('\n', 1)
    title = title.lstrip('# ').strip()
    require(tag in title and not re.search(r'(?im)^-\s+ZIP\s+', notes), 'Use the tag in the title and omit checksum lines.')
    body = notes.strip() + f'\n\n### SHA-256\n\n- ZIP　{digest.upper()}\n- EXE　{exe_digest.upper()}\n'
    require(gitee('', token).get('full_name') == GE, 'Check Gitee repository access.')
    require(gitee('')['public'], 'Gitee mirror is not public.')
    require(run('gh', 'api', 'user', '--jq', '.login') == 'PurpleScorpion', 'Check GitHub account.')
    push(tag, token)
    release = next((r for r in gitee('/releases?per_page=100', token) if r['tag_name'] == tag), None)
    if not release:
        release = gitee('/releases', token, dict(tag_name=tag, name=title, body=body,
                                                 target_commitish='main', prerelease=False))
    require(not release['prerelease'] and digest in release['body'].lower(), 'Conflicting Gitee release.')
    if not any(a['name'] == name for a in (release.get('assets') or [])):
        upload(release['id'], name, data, token)
    url = 'https://gitee.com/' + GE + '/releases/download/' + tag + '/' + name
    with request.urlopen(url, timeout=90) as response:
        require(sha(response.read(len(data)+1)) == digest, 'Public Gitee ZIP hash mismatch.')
    print('Gitee verified', tag, flush=True)
    gh = github_release(tag)
    with tempfile.TemporaryDirectory() as temp:
        package = Path(temp) / name
        package.write_bytes(data)
        if not gh:
            text = Path(temp) / 'notes.md'
            text.write_text(body, encoding='utf-8')
            run('gh', 'release', 'create', tag, str(package), '--repo', GH, '--verify-tag',
                '--latest', '--title', title, '--notes-file', str(text))
        elif not any(a['name'] == name for a in gh['assets']):
            require(digest in gh['body'].lower(), 'Conflicting GitHub release.')
            run('gh', 'release', 'upload', tag, str(package), '--repo', GH)
    verify_latest(tag, name, digest)


def verify_latest(tag, name, digest):
    # An immediate unauthenticated lookup can return a cached pre-publication 404.
    # Poll metadata only. Never repeat an upload in response to a stale lookup.
    for delay in (0, 2, 5, 10, 20):
        time.sleep(delay)
        try:
            gh = json.loads(run('gh', 'api', 'repos/'+GH+'/releases/latest'))
            ge = gitee('/releases/latest')
        except (OSError, subprocess.CalledProcessError, ValueError):
            continue
        if gh.get('tag_name') != tag or ge.get('tag_name') != tag:
            continue
        if gh.get('prerelease') or ge.get('prerelease') or gh.get('draft'):
            continue
        if not any(a['name'] == name for a in ge.get('assets') or []):
            continue
        if not any(a['name'] == name and a.get('state') == 'uploaded' and
                   a.get('digest') == 'sha256:'+digest for a in gh.get('assets') or []):
            continue
        require(digest in ge['body'].lower(), 'Check Gitee release checksum.')
        print('GitHub + Gitee verified', tag, digest)
        return
    raise SystemExit('Latest release metadata not confirmed. Check both hosts and retry with the same ZIP.')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('tag')
    parser.add_argument('archive', type=Path)
    parser.add_argument('notes', type=Path)
    options = parser.parse_args()
    try:
        publish(options, getpass('Gitee token (not saved): '))
    except (OSError, subprocess.CalledProcessError, ValueError) as exc:
        sys.exit('Publication incomplete: '+type(exc).__name__+' '+str(getattr(exc, 'code', ''))+
                 '. Check the network and permissions, then retry with the original ZIP.')
