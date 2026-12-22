import json
from pathlib import Path
import tempfile
import unittest

import build_atlas286 as atlas


class AtlasImageTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.directory = Path(self.temp.name)
        self.image = bytes(65536)
        (self.directory / 'combined.rom').write_bytes(self.image)
        self.manifest = {
            'mode': 'release', 'board': 'pb686', 'commit': atlas.COMMIT[:7], 'clean': True,
            'files': [{'role': 'combined', 'name': 'combined.rom', 'size': len(self.image),
                       'sha256': atlas.sha256(self.image)}],
        }

    def write_manifest(self):
        (self.directory / 'RELEASE-test-COMBINED.manifest.json').write_text(
            json.dumps(self.manifest), encoding='utf-8')

    def test_verified_image(self):
        self.write_manifest()
        self.assertEqual(self.image, atlas.verified_image(self.directory))

    def test_rejects_wrong_identity(self):
        self.manifest['commit'] = 'wrong'
        self.write_manifest()
        with self.assertRaises(ValueError):
            atlas.verified_image(self.directory)

    def test_rejects_wrong_hash(self):
        self.manifest['files'][0]['sha256'] = '0' * 64
        self.write_manifest()
        with self.assertRaises(ValueError):
            atlas.verified_image(self.directory)

    def test_rejects_path_traversal(self):
        self.manifest['files'][0]['name'] = '../combined.rom'
        self.write_manifest()
        with self.assertRaises(ValueError):
            atlas.verified_image(self.directory)

    def test_does_not_overwrite_output(self):
        output = self.directory / 'existing.rom'
        output.write_bytes(b'original')
        with self.assertRaises(ValueError):
            atlas.build(self.directory, self.directory, output)
        self.assertEqual(b'original', output.read_bytes())


if __name__ == '__main__':
    unittest.main()
