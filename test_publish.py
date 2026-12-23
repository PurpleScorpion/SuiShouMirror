"""Offline checks for release notes and notices shared by all three hosts."""
import io
import json
from unittest.mock import patch
import publish
import unittest
import warnings
import zipfile

from publish import ROOT, validate_notes, validate_notices


class NotesTests(unittest.TestCase):
    def test_shared_notes(self):
        for first, second in [('## 简体中文\n- 修复问题', '## English\n- Fix a problem'),
                              ('## English\nWindows fixes', '## 简体中文\n更新内容')]:
            with self.subTest(first=first):
                validate_notes(first + '\n\n' + second)
                validate_notes((first + '\n' + second + '\n## 下载 / Downloads\n- Installer').replace('\n', '\r\n'))

    def test_missing_or_unreadable_translations(self):
        for notes in ['- 修改\n- Changes',
                      '## 简体中文\n- 修改',
                      '## English\n- Changes',
                      '## 简体中文\n- 修改\n## English\n\n## 下载 / Downloads\n- Installer',
                      '## 简体中文\n- 修改\n## English\n### Heading\n[Link](url)',
                      '## 简体中文\n- 修改\n## English\n- Changes\n## English\n- Duplicate',
                      '## 简体中文\n- 修改\n## 下载 / Downloads\n## English\n- Changes',
                      '## 简体中文\n- 修改\n### SHA-256\n## English\n- Changes',
                      '## 简体中文\n- 修改\n## English\n- Changes\n- SETUP　' + '0'*64]:
            with self.subTest(notes=notes), self.assertRaises(SystemExit):
                validate_notes(notes)


class NoticeTests(unittest.TestCase):
    def test_same_document_in_zip_and_app(self):
        data = (ROOT / 'packaging' / '许可与第三方声明.txt').read_bytes()
        app = b'MZ...' + data + b'...'
        validate_notices(data, app)
        for text, program in [(data[1:], app), (data, b'MZ...'), (data, app[:-20])]:
            with self.assertRaises(SystemExit):
                validate_notices(text, program)
        for source in ['LICENSE', 'licenses/scrcpy-Apache-2.0.txt', 'licenses/QRCoder-MIT.txt']:
            with self.subTest(source=source):
                original = (ROOT / source).read_text(encoding='utf-8-sig').strip()
                self.assertIn(original, data.decode('utf-8-sig').replace('\r\n', '\n'))


class DistributionTests(unittest.TestCase):
    def test_nested_component_notices(self):
        data = (ROOT / 'packaging' / '许可与第三方声明.txt').read_text(encoding='utf-8-sig')
        for term in ('Adrien Descamps', '1998, 1999 by Lucent Technologies', 'Softweyr LLC',
                     'Zope Public License', 'Todd C. Miller', '2000 The NetBSD Foundation',
                     'Two Orioles, LLC', 'Kotlin', 'JetBrains', 'zlib 1.3.1', 'HIDAPI',
                     '--use-local-libraries', 'third-party-sources.zip', 'reverse engineering'):
            with self.subTest(term=term):
                self.assertTrue(term in data, 'Missing ' + term)

    def test_sources_are_checked_before_upload(self):
        import third_party
        for corruption in ('missing', 'modified', 'extra', 'duplicate'):
            with self.subTest(corruption=corruption):
                payload = io.BytesIO()
                with zipfile.ZipFile(payload, 'w') as package:
                    package.writestr('a', b'wrong' if corruption == 'modified' else b'original')
                    if corruption != 'missing':
                        package.writestr('b', b'script')
                    if corruption == 'extra':
                        package.writestr('other.exe', b'test')
                    if corruption == 'duplicate':
                        with warnings.catch_warnings():
                            warnings.simplefilter('ignore', UserWarning)
                            package.writestr('b', b'script')
                with self.assertRaises(ValueError):
                    third_party.verify(payload.getvalue(), {'a':third_party.sha(b'original'), 'b':third_party.sha(b'script')})

    def test_source_checksum_separate_from_update(self):
        with self.assertRaises(SystemExit):
            validate_notes('## 简体中文\n- 更新\n## English\n- Test\n- SOURCES ' + '0'*64)


class HostingTests(unittest.TestCase):
    tag = 'v1.2.3'
    title = 'Test v1.2.3'
    packages = {'sources.zip': b'sources', 'portable.zip': b'portable', 'setup.exe': b'installer'}

    def test_download_links_and_readme(self):
        notes = '## 简体中文\n- 更新\n## English\n- Changes'
        for extra in ('', '\n## 下载 / Downloads\n\nLibrary notice'):
            body = publish.download_notes(notes + extra, self.tag, 'portable.zip', 'setup.exe', 'sources.zip')
            self.assertEqual(body.count('## 下载 / Downloads'), 1)
            self.assertEqual(body.count('/releases/download/v1.2.3/'), 6)
            self.assertNotIn('gitee.com', body)
            self.assertEqual('Library notice' in body, bool(extra))
            publish.validate_readme(body, self.tag, self.packages)
            for invalid in (body.replace('https://cnb.cool', 'https://example.org'), body.replace('setup.exe', 'other.exe'),
                            body + '\nhttps://gitee.com/' + publish.GE + '/releases/download/v1.2.3/portable.zip'):
                with self.assertRaises(SystemExit):
                    publish.validate_readme(invalid, self.tag, self.packages)

    def test_announce_only_after_both_hosts_are_ready(self):
        events = []
        body = 'release notes'
        def gitee(path, token, data=None):
            if path == '':
                return dict(full_name=publish.GE, public=True)
            if path == '/releases?per_page=100':
                return []
            self.assertEqual(path, '/releases')
            self.assertEqual(data, dict(tag_name=self.tag, name=self.title, body=body,
                                        target_commitish='main', prerelease=False))
            events.append('gitee notes')
            return dict(data, assets=[])
        def run(*args):
            if args[:3] == ('git', 'branch', '--show-current'):
                return 'main'
            if args[:2] == ('git', 'status'):
                return ''
            if args[:2] == ('git', 'rev-parse'):
                return 'commit'
            if args[:3] == ('gh', 'api', 'user'):
                return 'PurpleScorpion'
            if args[:3] == ('gh', 'release', 'create'):
                from pathlib import Path
                self.assertEqual({Path(f).name:Path(f).read_bytes() for f in args[4:args.index('--repo')]}, self.packages)
                events.append('github files')
                return ''
            self.assertEqual(args, ('gh', 'api', 'repos/'+publish.GH+'/releases/latest'))
            events.append('github checksums')
            return json.dumps(dict(tag_name=self.tag, name=self.title, body=body, draft=False,
                                   prerelease=False, assets=[dict(name=n, state='uploaded',
                                   digest='sha256:'+publish.sha(d)) for n,d in self.packages.items()]))
        def cnb(tag, title, notes, packages, token):
            self.assertEqual(packages, self.packages)
            events.append('cnb files')
        with patch.multiple(publish, getpass=lambda *a: 'test', run=run, gitee=gitee, cnb_token=lambda: 'test',
                            cnb_access=lambda *_: None, push=lambda *_: None, cnb_release=cnb, github_release=lambda _: None):
            publish.publish(self.tag, self.title, body, self.packages)
            self.assertEqual(events, ['cnb files', 'github files', 'github checksums', 'gitee notes'])
            events.clear()
            with patch.object(publish, 'verify_github', side_effect=SystemExit('missing file')):
                with self.assertRaises(SystemExit):
                    publish.publish(self.tag, self.title, body, self.packages)
            self.assertEqual(events, ['cnb files', 'github files'])

    def test_existing_release_never_replaced(self):
        release = dict(tag_name=self.tag, name=self.title, body='line one\r\nline two\n', prerelease=False)
        with patch.object(publish, 'gitee', return_value=[release]) as api:
            publish.publish_gitee_notes(self.tag, self.title, 'line one\nline two', 'test')
            api.assert_called_once_with('/releases?per_page=100', 'test')
            with self.assertRaises(SystemExit):
                publish.publish_gitee_notes(self.tag, self.title, 'changed', 'test')
            self.assertEqual(api.call_count, 2)

    def test_no_gitee_package_upload_endpoint(self):
        with self.assertRaises(SystemExit):
            publish.gitee('/releases/1/attach_files', 'test', b'unused')


if __name__ == '__main__':
    unittest.main()
