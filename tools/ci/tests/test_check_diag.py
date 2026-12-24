"""tools/check_diag.py（診斷檔的 schema 檢查工具）。"""
import copy
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[2]))

import check_diag  # noqa: E402

# 與 client DiagnosticsBuilder 輸出相同的結構。
VALID = {
    "schemaVersion": 1,
    "utc": "2026-11-08T05:15:30.1234567Z",
    "clientBuild": "40743",
    "pluginVersion": "0.1.0",
    "serverModVersion": "0.1.0",
    "handshake": {"state": "Ready", "config": {"Protocol": 1}},
    "groups": {
        "Core": {"state": "On"},
        "Feed": {"state": "Faulted", "faultedAt": "2026-11-08T05:15:29.0000000Z", "lastError": "boom"},
        "Firing": {"state": "Missing", "missingTargets": ["LauncherFire: ambiguous"]},
        "Animation": {"state": "Blocked"},
        "Hud": {"state": "Blocked"},
    },
    "incompatiblePlugins": ["com.fika.core"],
    "feedSnapshot": None,
    "recentLog": ["2026-11-08T05:15:00Z Info [Masterkey] client build 40743 OK"],
}


def with_change(**changes):
    doc = copy.deepcopy(VALID)
    doc.update(changes)
    return doc


def test_valid_document_has_no_problems():
    assert check_diag.problems(VALID) == []


def test_missing_and_unknown_fields():
    doc = copy.deepcopy(VALID)
    del doc["recentLog"]
    doc["extra"] = 1
    found = check_diag.problems(doc)
    assert "missing field 'recentLog'" in found
    assert "unknown field 'extra'" in found


def test_bad_values_are_reported():
    assert "schemaVersion must be 1" in check_diag.problems(with_change(schemaVersion=2))
    assert "utc is not an ISO 8601 time" in check_diag.problems(with_change(utc="yesterday"))
    assert any("handshake.state" in p for p in check_diag.problems(with_change(handshake={"state": "Maybe"})))
    assert "a failed handshake needs an MK-C code" in check_diag.problems(with_change(handshake={"state": "Failed"}))
    assert "unknown group 'Sound'" in check_diag.problems(with_change(groups={"Sound": {"state": "On"}}))
    assert "groups.Feed is Faulted without faultedAt" in check_diag.problems(with_change(groups={"Feed": {"state": "Faulted"}}))
    assert "feedSnapshot must be null or an object" in check_diag.problems(with_change(feedSnapshot=[1]))
    assert any("recentLog has 201" in p for p in check_diag.problems(with_change(recentLog=["x"] * 201)))


def test_cli_exit_codes(tmp_path):
    good, bad = tmp_path / "good.json", tmp_path / "bad.json"
    good.write_text(json.dumps(VALID), encoding="utf-8")
    bad.write_text(json.dumps(with_change(schemaVersion=0)), encoding="utf-8")
    assert check_diag.main([str(good)]) == 0
    assert check_diag.main([str(good), str(bad)]) == 1
    assert check_diag.main([str(tmp_path / "missing.json")]) == 2
    assert check_diag.main([]) == 2
