"""Offline checks for release notes and notices shared by all three hosts."""
import io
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


if __name__ == '__main__':
    unittest.main()
