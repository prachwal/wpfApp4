"""Exercise MCP capture startup and cleanup without starting WpfApp4."""

import importlib.util
import io
import json
from pathlib import Path
import subprocess
import tempfile
from types import SimpleNamespace
import unittest
from unittest.mock import MagicMock, patch

from material_manifest import init_workspace


class Response(io.BytesIO):
    headers = {}


def load_capture():
    spec = importlib.util.spec_from_file_location("sord_capture", Path(__file__).with_name("capture-sord-pt5.py"))
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


class CaptureLifecycleTests(unittest.TestCase):
    def test_failed_mcp_removal_still_terminates_and_kills_app(self):
        capture = load_capture()
        calls = []

        def urlopen(request, **_):
            if isinstance(request, str):
                return Response()
            body = json.loads(request.data)
            method = body["method"]
            result = {}
            if method == "tools/call":
                name = body["params"]["name"]
                args = body["params"]["arguments"]
                calls.append((name, args))
                if name == "machines_control" and args["action"] == "remove":
                    return Response(b"invalid JSON")
                value = ({"instanceId": "test"} if name == "machines_control" and args["action"] == "add"
                         else {"success": False, "reason": "open failed"} if name == "machines_control"
                         else {"version": "test"})
                result = {"content": [{"text": json.dumps(value)}]}
            if method == "notifications/initialized":
                return Response()
            return Response(json.dumps({"result": result}).encode())

        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            workspace = init_workspace(root / "materials")
            app, basic = root / "app.exe", root / "basic.bin"
            app.with_suffix(".dll").write_bytes(b"app")
            basic.write_bytes(b"basic")
            argv = ["capture", "--app", str(app), "--basic", str(basic), "--workspace", str(workspace), "--name", "test"]
            process = MagicMock()
            process.wait.side_effect = [subprocess.TimeoutExpired("app", 10), 0]
            with (patch("sys.argv", argv), patch.object(capture.socket, "socket"),
                  patch.object(capture.urllib.request, "urlopen", side_effect=urlopen),
                  patch.object(capture.subprocess, "Popen", return_value=process),
                  patch.object(capture.subprocess, "STARTUPINFO", return_value=SimpleNamespace(dwFlags=0), create=True),
                  patch.object(capture.subprocess, "STARTF_USESHOWWINDOW", 1, create=True)):
                with self.assertRaisesRegex(RuntimeError, "open failed"):
                    capture.main()
            self.assertIn(("machines_control", {"action": "remove", "instanceId": "test", "force": True}), calls)
            process.terminate.assert_called_once()
            process.kill.assert_called_once()
            self.assertEqual(process.wait.call_count, 2)

    def test_invalid_prefix_does_not_launch_app(self):
        capture = load_capture()
        with patch("sys.argv", ["capture", "--app", "app.exe", "--basic", "basic.bin",
                                "--workspace", ".", "--name", "../bad"]), \
                patch.object(capture.subprocess, "Popen") as launch, patch("sys.stderr", new_callable=io.StringIO):
            with self.assertRaises(SystemExit) as result:
                capture.main()
            self.assertEqual(result.exception.code, 2)
            launch.assert_not_called()


if __name__ == "__main__":
    unittest.main()
