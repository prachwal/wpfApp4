import io
import unittest

from oracle_86box import Client, contains_path, prompt, run_benchmarks, wait_screen
from pathlib import Path


class Stream:
    def __init__(self, replies):
        self.replies = io.BytesIO(replies)
        self.sent = []

    def write(self, data):
        self.sent.append(data)

    def flush(self):
        pass

    def readline(self):
        return self.replies.readline()


class Guest:
    def __init__(self):
        self.stage = 0
        self.commands = []

    def screen(self):
        return ("A:\\>", "RESULT DHRY runs=100 ticks=364 dps=5.0 A:\\>",
                "CPU Clock: 6.792 MHz Video: 677.00 chr/ms")[self.stage]

    def type_command(self, command):
        self.commands.append(command)
        self.stage += 1


class Oracle86BoxTests(unittest.TestCase):
    def test_protocol_and_safe_keyboard(self):
        stream = Stream(b'{"ok":true}\n' * 13)
        client = Client(stream, "token")
        client.type_command("X /01")
        self.assertEqual(b"auth token\n", stream.sent[0])
        self.assertEqual(b"key down 45\n", stream.sent[1])
        self.assertEqual(b"key up 45\n", stream.sent[2])
        self.assertEqual(b"key up 28\n", stream.sent[-1])
        with self.assertRaises(ValueError):
            client.type_command("DIR & EXIT")
        with self.assertRaises(ValueError):
            Client(Stream(b'{"ok":false,"error":"denied"}\n'), "token")

    def test_screen_and_benchmarks(self):
        client = Client(Stream(b'{"ok":true}\n{"ok":true,"chars":["413a5c3e"]}\n'), "token")
        self.assertEqual(0, prompt(client.screen()))
        graphics = Client(Stream(b'{"ok":true}\n{"ok":false,"error":"not a text mode"}\n'), "token")
        self.assertEqual("", graphics.screen())
        guest = Guest()
        results = run_benchmarks(guest, "DHRY8", "SPEEDCOM /B",
                                 r"CPU Clock: (?<score>[0-9.]+) MHz", r"Video: [0-9.]+ chr/ms")
        self.assertEqual(["DHRY8", "SPEEDCOM /B"], guest.commands)
        self.assertEqual([5.0, 6.792], [result["Score"] for result in results])

    def test_timeout_and_path(self):
        guest = Guest()
        guest.command = lambda command: None
        with self.assertRaises(ValueError):
            wait_screen(guest, lambda screen: False, 1000)
        path = Path(__file__).resolve()
        self.assertTrue(contains_path({"floppy": [{"image": str(path)}]}, path))
        self.assertFalse(contains_path({"floppy": "A:"}, path))


if __name__ == "__main__":
    unittest.main()
