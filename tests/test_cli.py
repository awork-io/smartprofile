"""Black-box contract tests against the installed .NET tool."""
import gzip
import json
import os
from pathlib import Path
import subprocess
import tempfile
import unittest

TOOL = os.environ.get("SMARTPROFILE", "smartprofile")


class CliTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)

    def cli(self, *args, status=0):
        proc = subprocess.run([TOOL, *args], capture_output=True, text=True, timeout=30)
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

    def test_refuse_different_selections_and_outcomes(self):
        for other in (self.trx("b", 4, case="two"), self.trx("c", 2, "NotExecuted")):
            error = self.cli("compare", self.trx("a", 8), other, status=2)
            self.assertEqual(error["error"]["code"], "invalid_capture")

    def test_weighted_recursion_and_inactive_threads(self):
        data = self.cli("report", "examples/checkout", "--focus", "total", "--top", "2")
        profile = data["profile"]
        self.assertEqual(profile["matchedPercent"], 75)
        self.assertEqual(profile["inactiveThreadMs"], 3)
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

    def test_incomplete_capture(self):
        (self.root / "sharp.ndjson").write_text('{"kind":"attached","pid":123}\n')
        self.assertEqual(self.cli("report", self.root, status=2)["error"]["code"], "invalid_capture")

    def test_invalid_args_do_not_start_capture(self):
        for args in (["attach", "1", "--seconds", "0"], ["report", ".", "--typo", "1"],
                     ["attach", "1", "--seconds", "1", "--out", self.root]):
            self.assertEqual(self.cli(*args, status=2)["error"]["code"], "invalid_arguments")

    def test_doctor(self):
        self.assertIn("runtime", self.cli("doctor"))


if __name__ == "__main__":
    unittest.main()
