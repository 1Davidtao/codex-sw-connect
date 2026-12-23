"""Read-only MCP tests. Python 3.9+, no Python CAD packages required."""
import json
import os
import subprocess
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]


class BridgeTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        config = Path(os.environ["LOCALAPPDATA"]) / "CodexSW/sw-local/plugins/sw-connect/.mcp.json"
        exe = json.loads(config.read_text(encoding="utf-8"))["mcpServers"]["solidworks_local"]["command"]
        cls.proc = subprocess.Popen([exe], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                                    text=True, encoding="utf-8")

    @classmethod
    def tearDownClass(cls):
        cls.proc.stdin.close()
        cls.proc.wait(timeout=5)
        cls.proc.stdout.close()

    def send(self, method, **params):
        self.proc.stdin.write(json.dumps(dict(jsonrpc="2.0", id=1, method=method, params=params)) + "\n")
        self.proc.stdin.flush()
        return json.loads(self.proc.stdout.readline())["result"]

    def test_tools(self):
        tools = self.send("tools/list")["tools"]
        self.assertEqual({t["name"] for t in tools}, {
            "sw_connect", "sw_components", "sw_geometry", "sw_dimensions", "sw_position",
            "sw_view", "sw_plan", "sw_build", "sw_dwg", "sw_parameters"})
        for t in tools:
            self.assertEqual(t["annotations"]["readOnlyHint"], t["name"] not in ("sw_view", "sw_build"))

    def test_plans(self):
        for name, count in [("plate-and-pad", 2), ("plate-and-spacers", 3)]:
            args = json.loads((ROOT / "examples" / (name + ".json")).read_text(encoding="utf-8"))
            result = self.send("tools/call", name="sw_plan", arguments=args)
            self.assertFalse(result["isError"])
            rows = json.loads(result["content"][0]["text"])["nominal"]
            self.assertEqual(len(rows), count)
            if count == 2:
                self.assertEqual([r["volumeMm3"] for r in rows], [48000, 28800])
                self.assertEqual(rows[0]["max"][2], rows[1]["min"][2])

    def test_invalid_input(self):
        part = dict(shape="box", length=10, width=20, height=5)
        hole = dict(x=0, y=0, diameter=2)
        good = dict(requestId="test", parts=[part])
        cases = [dict(good, requestId="../test"), dict(good, requestId="test\n"),
                 dict(good, path="elsewhere"), dict(good, script="noop"),
                 dict(good, parts=[dict(shape="dwg", height=4, profileId=2)]),
                 dict(good, parts=[dict(part, profileId=3)]), dict(good, parts=[dict(part, explodeZ=5)]),
                 dict(good, parts=[]), dict(good, parts=[part] * 17), dict(good, parts=[None])]
        cases.extend(dict(good, parts=[dict(part, **change)]) for change in [
            dict(length=-1), dict(width="20"), dict(height=0), dict(width=3001), dict(diameter=9),
            dict(color="red"), dict(shape="other"), dict(x=1), dict(holes=[hole, hole]),
            dict(holes=[dict(hole, x=4)]), dict(holes=[dict(hole, extra=True)])])
        for args in cases:
            with self.subTest(args=args):
                result = self.send("tools/call", name="sw_plan", arguments=args)
                self.assertTrue(result["isError"])


if __name__ == "__main__":
    unittest.main()
