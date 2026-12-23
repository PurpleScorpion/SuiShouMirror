"""Offline checks for the one release description shared by all three hosts."""
import unittest

from publish import validate_notes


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


if __name__ == '__main__':
    unittest.main()
