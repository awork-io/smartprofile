"""Black-box contract tests against the installed .NET tool."""
import gzip
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

TOOL = os.environ.get("SMARTPROFILE", "smartprofile")


class CliTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)

    def cli(self, *args, status=0, env=None):
        proc = subprocess.run([TOOL, *args], capture_output=True, text=True, timeout=60, env={**os.environ, **(env or {})})
        self.assertEqual(proc.returncode, status, (proc.stderr, proc.stdout[:300]))
        result = json.loads(proc.stdout)
        self.assertEqual(result["schemaVersion"], 1)
        return result

    def trx(self, name, seconds, outcome="Passed", case="one"):
        path = self.root / name
        path.write_text(f"""<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
            <Times start="2026-01-01T10:00:00Z" finish="2026-01-01T10:00:{seconds:02}Z"/>
            <Results><UnitTestResult testId="A" testName="{case}" outcome="{outcome}" startTime="2026-01-01T10:00:01Z"/></Results>
            <TestDefinitions><UnitTest id="A"><TestMethod className="App.Tests"/></UnitTest></TestDefinitions>
            </TestRun>""")
        return path

    def test_compare(self):
        data = self.cli("compare", self.trx("a", 8), self.trx("b", 6))
        self.assertEqual(data["elapsedChangePercent"], -25)
        self.assertEqual(data["after"]["beforeFirstTestSeconds"], 1)

    def test_timeline_shows_idle_start_and_image_pulls(self):
        path = self.root / "ci.trx"
        path.write_text("""<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
            <Times start="2026-01-01T10:00:00Z" finish="2026-01-01T10:00:20Z"/>
            <Results>
            <UnitTestResult testId="A" testName="one" outcome="Passed" startTime="2026-01-01T10:00:10Z" endTime="2026-01-01T10:00:20Z"><Output><StdOut>[testcontainers.org 00:00:00.50] Connected to Docker
[testcontainers.org 00:00:08.00] Docker image example/sql:1 created</StdOut></Output></UnitTestResult>
            <UnitTestResult testId="B" testName="two" outcome="Passed" startTime="2026-01-01T10:00:10Z" endTime="2026-01-01T10:00:15Z"/>
            <UnitTestResult testId="B" testName="hook failed" outcome="Failed" startTime="0001-01-01T00:00:00Z" endTime="0001-01-01T00:00:00Z"/>
            </Results>
            <TestDefinitions><UnitTest id="A"><TestMethod className="App.Slow"/></UnitTest>
            <UnitTest id="B"><TestMethod className="App.Fast"/></UnitTest></TestDefinitions>
            </TestRun>""")
        data = self.cli("timeline", path, "--top", "1")
        self.assertEqual(data["tests"]["beforeFirstTestSeconds"], 10)
        self.assertEqual([s["activeTests"] for s in data["steps"]], [0] * 10 + [2] * 5 + [1] * 5)
        self.assertEqual(data["steps"][10]["busiestClasses"], ["App.Slow", "App.Fast"])
        self.assertEqual(data["steps"][10]["started"], 2)
        self.assertEqual(data["averageActiveTests"], 0.8)
        self.assertEqual(data["tests"]["failed"], 1)
        self.assertEqual(data["imagePulls"], [{"image": "example/sql:1", "seconds": 7.5}])
        self.assertEqual(data["slowestClasses"], [{"name": "App.Slow", "tests": 1, "testSeconds": 10}])

    def test_refuse_different_selections_and_outcomes(self):
        for other in (self.trx("b", 4, case="two"), self.trx("c", 2, "NotExecuted")):
            error = self.cli("compare", self.trx("a", 8), other, status=2)
            self.assertEqual(error["error"]["code"], "invalid_capture")

    def test_weighted_recursion_and_inactive_threads(self):
        data = self.cli("report", "examples/checkout", "--focus", "total", "--top", "2")
        profile = data["profile"]
        self.assertEqual(profile["matchedPercent"], 75)
        self.assertEqual(profile["inactiveThreadSamples"], 3)
        self.assertEqual(profile["weight"], 4)
        self.assertEqual(profile["subtree"]["weight"], 3)
        self.assertEqual(profile["subtree"]["self"][0]["percentOfFocus"], 100)
        self.assertEqual(profile["hottestInclusive"][0]["percent"], 100)
        self.assertEqual(profile["hottestInclusive"][1]["percent"], 75)
        self.assertIn("Checkout", profile["callers"][0]["name"])

    def test_focus_attributes_each_stack_once(self):
        with gzip.open(self.root / "stacks.tsv.gz", "wt") as f:
            f.write("123\tapp\tRead\tRead\tOpen\tStart\tStart\n")
            f.write("123\tapp\tStart\n")
            f.write("123\tapp\tOther\n")
        result = self.cli("report", self.root, "--focus", "start")["profile"]
        self.assertEqual(result["matchedPercent"], 66.67)
        tree = result["subtree"]
        self.assertEqual(tree["weight"], 2)
        self.assertEqual({row["name"] for row in tree["children"]}, {"Start", "[self]"})
        self.assertEqual({row["name"] for row in tree["self"]}, {"Start", "Read"})
        self.assertEqual(len(tree["inclusive"]), 3)
        for row in tree["inclusive"]:
            self.assertEqual(row["percentOfFocus"], 50)
            self.assertEqual(row["percentOfTotal"], 33.33)
        self.assertIsNone(self.cli("report", self.root, "--focus", "Missing")["profile"]["subtree"])

    def test_failed_tests_stay_failed_on_replay(self):
        self.trx("case.trx", 5, "Failed")
        with gzip.open(self.root / "stacks.tsv.gz", "wt") as f:
            f.write("123\tJIT code\tCart::Read\tCheckout::Run\n")
        result = self.cli("report", self.root, status=1)
        self.assertEqual(result["tests"][0]["failed"], 1)
        self.assertEqual(result["profile"]["hottestSelf"][0]["name"], "Cart::Read")

    def test_missing_or_malformed_capture(self):
        self.assertEqual(self.cli("report", self.root, status=2)["error"]["code"], "invalid_capture")
        with gzip.open(self.root / "stacks.tsv.gz", "wt") as f:
            f.write("123\n")
        self.assertEqual(self.cli("report", self.root, status=2)["error"]["code"], "invalid_capture")

    def test_compile_time_and_namespaces_name_the_cause(self):
        with gzip.open(self.root / "stacks.tsv.gz", "wt") as f:
            for _ in range(2):
                f.write("1\tlibclrjit.so\t[unknown] libclrjit.so\t[JIT compiler]\t[unknown] libcoreclr.so\t"
                        "System.Linq.Expressions.Expression`1[Shop.Cart]::Compile\tShop.Startup::Map\tTUnit.Core.Test::Run\n")
            f.write("1\tlibclrjit.so\t[unknown] libclrjit.so\t[JIT compiler]\t[unknown] libcoreclr.so\n")
            f.write("1\tJIT code\tShop.Cart+Item::Total\tSystem.Threading.Thread::Start\n")
        profile = self.cli("report", self.root)["profile"]
        self.assertEqual(profile["jit"], {"percent": 75, "causedBy": [
            {"name": "System.Linq.Expressions.Expression`1[Shop.Cart]::Compile", "percent": 50},
            {"name": "[background compilation]", "percent": 25}]})
        self.assertEqual(profile["namespaces"], [
            {"name": "Shop", "inclusivePercent": 75, "selfPercent": 25},
            {"name": "System.Linq.Expressions", "inclusivePercent": 50, "selfPercent": 50}])

    def test_attach_reads_a_live_process(self):
        project = Path(__file__).parent / "Workload"
        subprocess.run(["dotnet", "build", project, "-c", "Release", "-o", self.root / "app"], check=True, capture_output=True)
        with subprocess.Popen(["dotnet", self.root / "app" / "Workload.dll"], stdout=subprocess.PIPE) as target:
            try:
                self.assertTrue(target.stdout.readline())
                out = self.root / "live"
                live = self.cli("attach", str(target.pid), "--seconds", "2", "--out", out, "--focus", "CountPrimes")
            finally:
                target.kill()
        self.assertGreater(live["profile"]["matchedPercent"], 50)
        self.assertGreater(live["profile"]["inactiveThreadSamples"], 0)
        self.assertEqual(self.cli("report", out, "--focus", "CountPrimes")["profile"], live["profile"])

    @unittest.skipUnless(sys.platform == "linux", "measure uses Linux perf")
    def test_measure_separates_a_change_from_noise(self):
        # Stands in for perf. The old build needs 200, 202, 204 instructions, the new one half of that.
        fake = self.root / "perf"
        fake.write_text("""#!/usr/bin/env python3
import os, pathlib, shutil, sys
args = sys.argv
results = pathlib.Path(args[args.index("--results-directory") + 1])
side, number = results.name.split("-")
count = (198 + 2 * int(number)) / (2 if os.environ.get("FAST") == "yes" else 1)
pathlib.Path(args[args.index("-o") + 1]).write_text(f"{count},,instructions:u,1\\n{count},msec,cpu-clock:u,1\\n")
shutil.copy(pathlib.Path(__file__).parent / (side + ".trx"), results / "run.trx")
""")
        fake.chmod(0o755)
        self.trx("before.trx", 8)
        self.trx("after.trx", 8)
        dll = self.root / "tests.dll"
        dll.touch()
        env = {"PERF": str(fake)}
        args = ("measure", dll, dll, "--filter", "/*/*/A/*", "--candidate-env", "FAST=yes", "--out")
        result = self.cli(*args, self.root / "m", env=env)
        self.assertEqual(result["instructions"], {
            "before": 202, "after": 101, "changePercent": -50, "noisePercent": 1.98, "aboveNoise": True})
        self.assertFalse(result["elapsedSeconds"]["aboveNoise"])

        self.trx("after.trx", 8, "Failed")
        error = self.cli(*args, self.root / "n", env=env, status=2)["error"]
        self.assertIn("only after: App.Tests.one Failed", error["message"])

    def test_invalid_args_do_not_start_capture(self):
        for args in (["attach", "1", "--seconds", "0"], ["report", ".", "--typo", "1"],
                     ["attach", "1", "--seconds", "1", "--out", self.root],
                     ["measure", "old.dll", "new.dll", "--filter", "x", "--out", "y"]):
            self.assertEqual(self.cli(*args, status=2)["error"]["code"], "invalid_arguments")

    def test_doctor(self):
        self.assertIn("runtime", self.cli("doctor"))


if __name__ == "__main__":
    unittest.main()
