"""Exercise the workflow's query arguments and aggregate validation with synthetic responses."""
import json
from pathlib import Path
import subprocess
import textwrap
import unittest


ROOT = Path(__file__).resolve().parents[2]
WORKFLOW = ROOT / ".github/workflows/task-api-compatibility-observation.yml"


def response(row):
    columns = [{"name": "legacyUsageCount"}, {"name": "collectorCoverageBuckets"}]
    return {"tables": [{"columns": columns, "rows": [row]}]}


class ObservationTests(unittest.TestCase):
    def observe(self, data):
        step = WORKFLOW.read_text().split(
            "      - name: Query compatibility events and create retirement evidence\n        run: |\n",
            1,
        )[1]
        body = textwrap.dedent(step.split("      - name:", 1)[0])
        body = body.replace('> "$RUNNER_TEMP/task-api-retirement-evidence.json"', "")
        stub = """
az() {
    if [[ $# -ne 13 || "$1 $2 $3" != 'monitor app-insights query' ||
          "$4 $5 $6 $7 $8" != '--app fixture-app --resource-group fixture-group --analytics-query' ||
          "$9" != *'ago(30d)'* || "${10} ${11} ${12} ${13}" != '--offset 30d --output json' ]]; then
        echo 'Unexpected telemetry query arguments' >&2
        return 1
    fi
    cat
}
"""
        return subprocess.run(
            ["/bin/bash", "--noprofile", "--norc", "-euo", "pipefail", "-c", stub + body],
            input=data, text=True, capture_output=True, timeout=5,
            env={
                "PATH": "/usr/bin:/bin:/opt/homebrew/bin:/usr/local/bin",
                "APPLICATION_INSIGHTS_APP_NAME": "fixture-app",
                "PRODUCTION_RESOURCE_GROUP": "fixture-group",
            },
        )

    def test_invalid_results_fail_before_evidence(self):
        rows = [[None, 55], [False, 55], ["0", 55], [-1, 55], [0, 55.5],
                [0, None], [0], [0, 55, 1], [], [0, "55"]]
        valid = response([0, 55])
        reversed_columns = response([0, 55])
        reversed_columns["tables"][0]["columns"].reverse()
        duplicate = response([0, 55])
        duplicate["tables"][0]["rows"].append([1, 55])
        cases = [response(row) for row in rows] + [
            {}, reversed_columns, duplicate, dict(valid, error={"code": "PartialError"}),
            {"tables": valid["tables"] * 2}, dict(valid, errors=[{"code": "PartialError"}]),
            response([9007199254740992, 55]), response([0, 62]),
        ]
        for data in [json.dumps(case) for case in cases] + ["", "{", json.dumps(valid) * 2]:
            with self.subTest(data=data):
                result = self.observe(data)
                self.assertNotEqual(result.returncode, 0)
                self.assertTrue(result.stdout.startswith("::error::Invalid or incomplete telemetry response."))
                self.assertNotIn('{', result.stdout)

    def test_valid_results_preserve_evidence_and_thresholds(self):
        for row, eligible in [([0, 55], True), ([0, 61], True), ([0, 54], False), ([1, 55], False), ([0, 0], False)]:
            with self.subTest(row=row):
                result = self.observe(json.dumps(response(row)))
                self.assertEqual(result.returncode == 0, eligible, result.stderr)
                report, end = json.JSONDecoder().raw_decode(result.stdout)
                tail = result.stdout[end:]
                if eligible:
                    self.assertEqual(tail.strip(), "")
                else:
                    self.assertTrue(tail.strip().startswith("::error::"))
                self.assertEqual(report["legacyUsageCount"], row[0])
                self.assertEqual(report["collectorCoverageBuckets"], row[1])
                self.assertIs(report["eligibleForBreakingRemoval"], eligible)


if __name__ == "__main__":
    unittest.main()
