"""Publish downloads on CNB and GitHub, and sync release metadata to Gitee."""
import third_party
import argparse
import base64
from getpass import getpass
import hashlib
import io
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import time
from urllib import request, error, parse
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


def gitee(path, token, data=None):
    # Gitee receives only repository and release metadata. No attachment upload endpoint.
    require(path in ('', '/releases?per_page=100', '/releases'), 'Unexpected Gitee endpoint.')
    require(data is None or (path == '/releases' and isinstance(data, dict)), 'Expected release metadata.')
    headers = {'User-Agent': 'SuiShouMirror-Publisher', 'Content-Type': 'application/json',
               'Authorization': 'token ' + token}
    req = request.Request(API + path, data=None if data is None else json.dumps(data).encode(), headers=headers)
    with request.build_opener(NoRedirect).open(req, timeout=100) as response:
        return json.load(response)


def github_release(tag):
    try:
        with request.urlopen(f'https://api.github.com/repos/{GH}/releases/tags/{tag}', timeout=20) as r:
            return json.load(r)
    except error.HTTPError as e:
        if e.code != 404:
            raise
        return None


CN = 'purplescorpion-2026/SuiShouMirror'
CNB = 'https://cnb.cool/' + CN
CNB_API = 'https://api.cnb.cool/' + CN
CNB_GIT = ('git', '-c', 'credential.useHttpPath=true', '-c', 'credential.username=cnb',
           '-c', 'credential.provider=generic', '-c', 'http.followRedirects=false')


def cnb_token():
    # The same repository-scoped credential is used by Git and by the release API.
    auth = subprocess.check_output([*CNB_GIT, 'credential', 'fill'], cwd=ROOT,
                                   input=('url=' + CNB + '\n\n').encode())
    creds = dict(line.split(b'=', 1) for line in auth.splitlines() if b'=' in line)
    require(creds.get(b'username') == b'cnb' and creds.get(b'password'), 'CNB credential unavailable.')
    return creds[b'password'].decode('ascii')


def cnb_api(path, token, data=None):
    require((not path or path.startswith('/')) and '..' not in path.split('/'), 'Invalid CNB endpoint.')
    headers = {'Authorization': 'Bearer ' + token, 'Accept': 'application/json',
               'Content-Type': 'application/json', 'User-Agent': 'SuiShouMirror-Publisher'}
    req = request.Request(CNB_API + path, data=None if data is None else json.dumps(data).encode(),
                          headers=headers)
    with request.build_opener(NoRedirect).open(req, timeout=60) as response:
        raw = response.read()
        return json.loads(raw) if raw.strip() else None


def cnb_access(token):
    info = cnb_api('', token)
    require(info['path'].lower() == CN.lower() and info['visibility_level'].lower() == 'public',
            'Check CNB repository path and visibility.')
    cnb_api('/-/releases?page_size=1', token)


def cnb_upload(release_id, name, payload, token):
    prefix = '/-/releases/' + str(release_id)
    slot = cnb_api(prefix + '/asset-upload-url', token,
                   dict(asset_name=name, size=len(payload), overwrite=False, ttl=0))
    dest = parse.urlsplit(slot['upload_url'])
    require(dest.scheme == 'https' and dest.port in (None,443) and not dest.username and
            dest.hostname.endswith(('.myqcloud.com', '.cnb.cool')), 'Unexpected CNB storage host.')
    confirm = parse.urljoin(CNB_API + '/', slot['verify_url'])
    require(confirm.startswith(CNB_API + prefix + '/asset-upload-confirmation/'),
            'Unexpected CNB confirmation endpoint.')
    # Storage receives only the signed URL, never the user's API token.
    req = request.Request(slot['upload_url'], data=payload, method='PUT',
                          headers={'Content-Type': 'application/octet-stream'})
    with request.build_opener(NoRedirect).open(req, timeout=180) as response:
        require(response.status in (200,201,204), 'CNB upload failed.')
    cnb_api(confirm[len(CNB_API):], token, {})


def cnb_release(tag, title, body, packages, token):
    endpoint = '/-/releases/tags/' + tag
    try:
        release = cnb_api(endpoint, token)
    except error.HTTPError as exc:
        if exc.code != 404:
            raise
        release = cnb_api('/-/releases', token, dict(tag_name=tag, target_commitish='main',
                          name=title, body=body, draft=False, prerelease=False, make_latest='true'))
    require(same_release(release, tag, title, body),
            'Conflicting CNB release. Existing files were not replaced.')
    for name, data in packages.items():
        if not any(a['name'] == name for a in (release.get('assets') or [])):
            cnb_upload(release['id'], name, data, token)
        url = CNB + '/-/releases/download/' + tag + '/' + name
        with request.urlopen(url, timeout=100) as response:
            require(sha(response.read(len(data) + 1)) == sha(data), 'CNB hash mismatch: ' + name)
        print('CNB verified', name, flush=True)
    current = cnb_api('/-/releases/latest', token)
    require(current.get('tag_name') == tag and set(packages).issubset(
        a['name'] for a in (current.get('assets') or [])), 'Check CNB latest release and retry.')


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
    run(*CNB_GIT, 'push', CNB, *refs)
    run('git', 'push', GIT, *refs, env=env)
    github = 'https://github.com/' + GH + '.git'
    run('git', 'push', '--atomic', github, *refs)
    expected = run('git', 'rev-parse', 'HEAD')
    for url in (CNB, GIT, github):
        remote = run('git', 'ls-remote', url, 'refs/heads/main', 'refs/tags/' + tag)
        require(set(remote.splitlines()) == {expected + '\trefs/heads/main',
                run('git', 'rev-parse', 'refs/tags/' + tag) + '\trefs/tags/' + tag},
                'Unexpected branch or tag on ' + url)


def validate_notes(notes):
    """The updater reads these Markdown sections from a single shared release body."""
    languages = ('## 简体中文', '## English')
    downloads = '## 下载 / Downloads'
    sections = {}
    current = None
    require(not re.search(r'(?im)^\s*-\s+(ZIP|EXE|SETUP|SOURCES)\s+', notes),
            'Omit checksum lines. The publisher adds them.')
    for raw in notes.splitlines():
        line = raw.strip()
        if line.startswith('## '):
            require(line in (*languages, downloads) and line not in sections and current != downloads,
                    'Use each language heading once and put ## 下载 / Downloads last.')
            current = line
            sections[current] = False
        elif line.startswith('### SHA'):
            raise SystemExit('Omit the SHA-256 heading. The publisher adds it.')
        elif line and not line.startswith(('#', '[')):
            require(current is not None, 'Put release notes under ## 简体中文 and ## English.')
            if line.replace('**', '').replace('`', '').strip() not in ('', '-', '*'):
                sections[current] = True
    require(all(sections.get(h) for h in languages),
            'Provide visible release notes under both ## 简体中文 and ## English.')


def validate_notices(packaged, app):
    """Check offline access in the standalone EXE, also embedded in the installer."""
    notices = (ROOT / 'packaging' / '许可与第三方声明.txt').read_bytes()
    require(notices and packaged == notices, 'Portable license mismatch.')
    require(notices in app, 'Missing or outdated embedded license notices.')


def download_urls(tag, name):
    suffix = f'/releases/download/{tag}/{name}'
    return (CNB + '/-' + suffix, 'https://github.com/' + GH + suffix)


def download_notes(notes, tag, portable, setup, sources):
    # Older clients require an attachment on the metadata host. Give them direct links on the release page.
    require('gitee.com/' + GE.lower() + '/releases/download/' not in notes.lower(),
            'Gitee is for release notes only. Use the generated download links.')
    heading = '## 下载 / Downloads'
    lines = [heading, '']
    for label, filename in [('安装版 / Installer', setup), ('便携版 / Portable ZIP', portable),
                            ('第三方源码 / Library sources', sources)]:
        cnb, github = download_urls(tag, filename)
        lines.append(f'- {label} · [CNB]({cnb}) · [GitHub]({github})')
    main, _, extra = notes.partition(heading)
    return '\n\n'.join(part for part in [main.strip(), '\n'.join(lines), extra.strip()] if part)


def validate_readme(text, tag, names):
    for name in names:
        for url in download_urls(tag, name):
            require('(' + url + ')' in text, 'Missing download link: ' + url)
    require('gitee.com/' + GE.lower() + '/releases/download/' not in text.lower(),
            'Remove Gitee attachment links from the README.')


def prepare_release(args):
    """Validate the exact bytes to upload against the source tree and published checksums."""
    tag = args.tag
    require(re.fullmatch(r'v[0-9]+\.[0-9]+\.[0-9]+', tag), 'Expected vX.Y.Z')
    source = (ROOT / 'Wizard.cs').read_text(encoding='utf-8-sig')
    require(f'[assembly: AssemblyVersion("{tag[1:]}.0")]' in source, 'Version mismatch in Wizard.cs.')
    require(not run('git', 'ls-files', '--', ':(icase)*.exe', ':(icase)*.zip'),
            'Publish EXE and ZIP files as release assets only.')
    name = f'SuiShouMirror-{tag}-win-x64.zip'
    data = args.archive.read_bytes()
    digest = sha(data)
    exe = f'便携版/随手投屏 {tag}.exe'
    templates = ROOT / 'packaging'
    with zipfile.ZipFile(io.BytesIO(data)) as z:
        files = {i.filename.replace('\\', '/'): i for i in z.infolist()}
        expected = {exe, '便携版/许可与第三方声明.txt', '便携版/使用前请读.txt'}
        require(len(z.infolist()) == len(expected) and files.keys() == expected, 'Unexpected package contents.')
        app = z.read(files[exe])
        require(app.startswith(b'MZ'), 'Invalid portable executable.')
        exe_digest = sha(app)
        readme = (templates / '使用前请读.txt').read_bytes()
        readme = readme.replace(b'{{tag}}', tag.encode()).replace(b'{{sha256}}', exe_digest.upper().encode())
        require(z.read(files['便携版/使用前请读.txt']) == readme, 'Portable instructions or EXE hash mismatch.')
        validate_notices(z.read(files['便携版/许可与第三方声明.txt']), app)
    title, notes = args.notes.read_text(encoding='utf-8-sig').strip().split('\n', 1)
    title = title.lstrip('# ').strip()
    require(re.search(r'(?<![\w.])' + re.escape(tag) + r'(?![\w.])', title), 'Use the tag in the title.')
    validate_notes(notes)
    setup_name = f'SuiShouMirror-{tag}-win-x64-setup.exe'
    source_name = third_party.asset(tag)
    notes = download_notes(notes, tag, name, setup_name, source_name)
    body = notes.strip() + f'\n\n### SHA-256\n\n- ZIP　{digest.upper()}\n- EXE　{exe_digest.upper()}\n'
    packages = {name: data}
    setup = args.archive.with_name(f'随手投屏 {tag} 安装版.exe')
    require(setup.is_file(), 'Missing installer.')
    installer = setup.read_bytes()
    require(installer.startswith(b'MZ') and app in installer,
            'Installer does not embed the verified portable EXE.')
    # Only hashes are committed. Pin both whole packages, including the installer wrapper.
    guide = (ROOT / 'docs' / 'installation.md').read_text(encoding='utf-8')
    require(guide.startswith(f'# 随手投屏 {tag} 安装版\n'), 'Installation guide version mismatch.')
    setup_digest = sha(installer)
    for label, value in [('安装版 EXE', setup_digest), ('便携版 ZIP', digest), ('两个版本的主程序', exe_digest)]:
        rows = [row for row in guide.splitlines() if row.startswith(f'| {label} |')]
        require(rows == [f'| {label} | {value.upper()} |'],
                f'docs/installation.md checksum mismatch: {label} {value.upper()}')
    packages[setup_name] = installer
    body += f'- SETUP　{setup_digest.upper()}\n'
    sources = (args.archive.parent / source_name).read_bytes()
    third_party.verify(sources, third_party.manifest(tag))
    require(source_name.encode() in app, 'Embedded notices must identify the matching source archive.')
    for doc in ('README.md', 'README.en.md'):
        validate_readme((ROOT / doc).read_text(encoding='utf-8'), tag, [name, setup_name, source_name])
    source_hash = sha(sources).upper()
    require(guide.splitlines().count('| 第三方源码 ZIP | ' + source_hash + ' |') == 1,
            'Library source checksum mismatch: ' + source_hash)
    body += f'- SOURCES　{source_hash}\n'
    # Upload matching sources before offering either executable.
    return title, body, {source_name: sources, **packages}


def publish(tag, title, body, packages):
    require(run('git', 'branch', '--show-current') == 'main' and not run('git', 'status', '--porcelain'),
            'Commit the release on a clean main branch first.')
    require(run('git', 'rev-parse', tag + '^{commit}') == run('git', 'rev-parse', 'HEAD'),
            'Tag must point to HEAD.')
    token = getpass('Gitee token (not saved): ')
    checks = {n: sha(b) for n, b in packages.items()}
    repo = gitee('', token)
    require(repo.get('full_name') == GE and repo['public'], 'Check public Gitee repository.')
    cn_token = cnb_token()
    cnb_access(cn_token)
    require(run('gh', 'api', 'user', '--jq', '.login') == 'PurpleScorpion', 'Check GitHub account.')
    push(tag, token)
    cnb_release(tag, title, body, packages, cn_token)
    gh = github_release(tag)
    if gh:
        require(same_release(gh, tag, title, body), 'Conflicting GitHub release.')
    with tempfile.TemporaryDirectory() as temp:
        paths = []
        for asset, payload in packages.items():
            if gh and any(a['name'] == asset for a in gh['assets']):
                continue
            package = Path(temp) / asset
            package.write_bytes(payload)
            paths.append(str(package))
        if not gh:
            text = Path(temp) / 'notes.md'
            text.write_text(body, encoding='utf-8')
            run('gh', 'release', 'create', tag, *paths, '--repo', GH, '--verify-tag',
                '--latest', '--title', title, '--notes-file', str(text))
        elif paths:
            run('gh', 'release', 'upload', tag, *paths, '--repo', GH)
    verify_github(tag, title, body, checks)
    # Announce a new version on Gitee only once both download hosts are ready.
    publish_gitee_notes(tag, title, body, token)


def same_release(release, tag, title, body):
    return (release.get('tag_name') == tag and not release.get('draft') and not release.get('prerelease')
            and release.get('name') == title and
            (release.get('body') or '').replace('\r\n', '\n').strip() == body.strip())


def publish_gitee_notes(tag, title, body, token):
    release = next((r for r in gitee('/releases?per_page=100', token) if r['tag_name'] == tag), None)
    if not release:
        release = gitee('/releases', token, dict(tag_name=tag, name=title, body=body,
                                                 target_commitish='main', prerelease=False))
    require(same_release(release, tag, title, body), 'Conflicting Gitee release. Existing files were not changed.')
    print('Gitee release notes published', tag, flush=True)


def verify_github(tag, title, body, checks):
    # Poll only metadata. Never repeat an upload in response to a stale lookup.
    for delay in (0, 2, 5, 10, 20):
        time.sleep(delay)
        try:
            gh = json.loads(run('gh', 'api', 'repos/'+GH+'/releases/latest'))
        except (OSError, subprocess.CalledProcessError, ValueError):
            continue
        if not same_release(gh, tag, title, body):
            continue
        uploaded = {a['name']: a.get('digest') for a in gh.get('assets') or [] if a.get('state') == 'uploaded'}
        if all(uploaded.get(name) == 'sha256:' + digest for name, digest in checks.items()):
            print('GitHub verified', tag, flush=True)
            return
    raise SystemExit('GitHub latest release not confirmed. Retry with the same artifacts.')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('tag')
    parser.add_argument('archive', type=Path)
    parser.add_argument('notes', type=Path)
    parser.add_argument('--check', action='store_true', help='Check local packages only. No credentials, network or publication.')
    options = parser.parse_args()
    try:
        title, body, packages = prepare_release(options)
        if options.check:
            print(title, body, sep='\n')
        else:
            publish(options.tag, title, body, packages)
    except zipfile.BadZipFile:
        sys.exit('Invalid portable ZIP.')
    except (OSError, subprocess.CalledProcessError, ValueError) as exc:
        if options.check:
            sys.exit('Local package check failed: ' + str(exc))
        sys.exit('Publication incomplete: '+type(exc).__name__+' '+str(getattr(exc, 'code', ''))+
                 '. Check the network and permissions, then retry with the original ZIP.')
