"""Run: python -m unittest discover -s tools/import-mcp"""
import shutil
import tempfile
import unittest
from pathlib import Path

import server

REAL_TASKS = server.TASKS


class ImportServerTests(unittest.TestCase):
    def setUp(self):
        self.dir = Path(tempfile.mkdtemp())
        self.addCleanup(shutil.rmtree, self.dir)
        self.write('T00-a.md', 'T00', 'brak', ['pierwszy', '(bramka) verify'])
        self.write('T01-b.md', 'T01', 'T00', ['drugi'])
        server.TASKS, server._verified = self.dir, None
        self.addCleanup(setattr, server, 'TASKS', REAL_TASKS)

    def write(self, name, task_id, deps, items):
        lines = [f'# {task_id} · Zadanie', '', '- Poziom: x', f'- Zależy od: {deps}', '- Blokada: brak', '']
        lines += [f'- [ ] **{task_id}.{n:02d}** {t}' for n, t in enumerate(items, 1)]
        (self.dir / name).write_text('\n'.join(lines) + '\n', encoding='utf-8')

    def call(self, name, **arguments):
        reply = server.handle({'id': 1, 'method': 'tools/call', 'params': {'name': name, 'arguments': arguments}})
        return reply['result']['isError'], reply['result']['content'][0]['text']

    def test_check_requires_evidence_and_finished_dependencies(self):
        self.assertTrue(self.call('import_check', item='T00.01', evidence='  ')[0])
        self.assertTrue(self.call('import_check', item='T01.01', evidence='ok')[0])
        self.assertFalse(self.call('import_check', item='T00.01', evidence='ok\nline two')[0])
        self.assertIn('- [x] **T00.01** pierwszy — _dowód: ok line two_', self.call('import_task', task='T00')[1])

    def test_gate_requires_green_verify_matching_current_sources(self):
        self.assertTrue(self.call('import_check', item='T00.02', evidence='ok')[0])
        server._verified = (0, 0)  # verify older than the sources
        self.assertTrue(self.call('import_check', item='T00.02', evidence='ok')[0])
        server._verified = server.source_snapshot()
        self.assertFalse(self.call('import_check', item='T00.02', evidence='ok')[0])

    def test_next_skips_blocked_and_waiting_tasks(self):
        self.call('import_block', task='T00', reason='brak ROM')
        self.assertIn('Brak dostępnych', self.call('import_next')[1])
        self.call('import_block', task='T00')
        self.assertTrue(self.call('import_next')[1].startswith('T00'))

    def test_uncheck_and_add_item(self):
        self.call('import_check', item='T00.01', evidence='ok')
        self.assertFalse(self.call('import_uncheck', item='T00.01', reason='regresja')[0])
        self.assertEqual('Dodano T00.03', self.call('import_add_item', task='T00', text='nowy')[1])
        items = server.load()['T00']['items']
        self.assertEqual([False, False, False], [done for _, done, _ in items])

    def test_rom_guard(self):
        self.assertEqual(['roms/c64/x.txt', 'tests/a.ROM', 'x\\y.bin'],
                         server.forbidden_files(['roms/c64/x.txt', 'tests/a.ROM', 'x\\y.bin', 'src/Roms.cs']))

    def test_guard_allows_only_the_pinned_font_bytes(self):
        (path, digest), = server.ALLOWED.items()
        self.assertEqual([], server.forbidden_files([path]))
        self.addCleanup(server.ALLOWED.__setitem__, path, digest)
        server.ALLOWED[path] = '0' * 64  # as if the file had been replaced
        self.assertEqual([path], server.forbidden_files([path]))

    def test_protocol(self):
        self.assertIsNone(server.handle({'method': 'notifications/initialized'}))
        names = [t['name'] for t in server.handle({'id': 1, 'method': 'tools/list'})['result']['tools']]
        self.assertIn('import_verify', names)
        self.assertEqual(-32601, server.handle({'id': 2, 'method': 'nope'})['error']['code'])

    def test_guard_rejects_fonts_and_allows_only_the_inventory_under_roms(self):
        fonts = ['a/ibm.f08', 'a/c64.64c', 'a/zx.ch8', 'a/linux.psf', 'a/x.TTF', 'a/y.woff2']
        self.assertEqual(fonts, server.forbidden_files(fonts))
        self.assertEqual(['roms/other.json'], server.forbidden_files(['roms/manifest.json', 'roms/other.json']))


class RealTaskFilesTests(unittest.TestCase):
    def test_ids_are_unique_and_dependencies_point_backwards(self):
        tasks = server.load(REAL_TASKS)
        self.assertEqual(len(tasks), len(list(REAL_TASKS.glob('T*.md'))))
        seen = set()
        for task in tasks.values():
            self.assertTrue(task['path'].name.startswith(task['id']))
            self.assertTrue(task['items'], task['id'])
            for item_id, _, _ in task['items']:
                self.assertTrue(item_id.startswith(task['id'] + '.'), item_id)
                self.assertNotIn(item_id, seen)
                seen.add(item_id)
            for dependency in task['deps']:
                self.assertIn(dependency, tasks)
                self.assertLess(dependency, task['id'])


if __name__ == '__main__':
    unittest.main()
