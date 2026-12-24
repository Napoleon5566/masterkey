"""baseline_io.py 的單元測試（baseline 統一格式）。

只在 tmp_path 寫檔，不碰正式 build/baseline.json 與任何 SPT 安裝。
執行：& .venv\\Scripts\\python.exe -m pytest tools/ci/tests
"""
from __future__ import annotations

import difflib
import importlib.util
import json
import sys
from pathlib import Path

_SPEC = importlib.util.spec_from_file_location(
    "baseline_io", Path(__file__).resolve().parents[2] / "baseline_io.py")
bio = importlib.util.module_from_spec(_SPEC)
sys.modules["baseline_io"] = bio
_SPEC.loader.exec_module(bio)

CHECK_ENV = {
    "schemaVersion": 1,
    "createdUtc": "2026-11-06T00:00:00Z",
    "sptRoot": "E:\\spt\\測試",
    "sptVersion": "4.1.3",
    "clientBuild": 40743,
    "clientVersionRaw": "0.16.9.40743",
    "unityVersion": "2022.3.43f1",
    "assemblyCSharpSha256": "a" * 64,
    "itemsJsonPath": "E:\\spt\\items.json",
    "itemsJsonSha256": "b" * 64,
    "tools": {"powershell": "5.1", "git": "2.47.0", "python": "3.13.1"},
}
DAILY = {
    "coreFiles": {"different": [], "onlyInTest": ["x"], "onlyInDaily": ["a", "b"], "compared": 64, "status": "match"},
    "patcherCount": 1, "pluginCount": 8, "serverModCount": 9, "clientVersionRaw": "0.16.9.40743",
    "clientBuild": 40743, "sptVersion": "4.1.3", "inventoriedUtc": "2026-11-06T01:00:00Z", "root": "E:\\daily",
}


def _changed_lines(a: str, b: str) -> list[str]:
    return [l for l in difflib.unified_diff(a.splitlines(), b.splitlines(), lineterm="", n=0)
            if l[:1] in "+-" and not l.startswith(("+++", "---"))]


def test_format_order_and_encoding(tmp_path: Path) -> None:
    p = tmp_path / "baseline.json"
    shuffled = dict(reversed(list(CHECK_ENV.items())))
    shuffled["zExtra"] = {"k": 1}
    shuffled["dailyInstall"] = DAILY
    bio.write(p, shuffled)
    raw = p.read_bytes()
    assert not raw.startswith(b"\xef\xbb\xbf")
    assert b"\r\n" not in raw and raw.endswith(b"}\n")
    text = raw.decode("utf-8")
    assert "測試" in text                         # ensure_ascii=False
    assert '\n  "schemaVersion": 1,' in text      # indent 2
    doc = json.loads(text)
    assert list(doc) == [k for k in bio.FIELD_ORDER if k in doc] + ["zExtra"]
    assert list(doc["dailyInstall"]) == list(bio.DAILY_ORDER)
    assert list(doc["dailyInstall"]["coreFiles"]) == list(bio.CORE_ORDER)
    assert list(doc["tools"]) == ["powershell", "git", "python"]   # map 維持寫入者順序
    assert doc == json.loads(json.dumps(shuffled))                  # 值不變


def test_idempotent(tmp_path: Path) -> None:
    p = tmp_path / "baseline.json"
    bio.write(p, {**CHECK_ENV, "dailyInstall": DAILY})
    first = p.read_bytes()
    bio.write(p, json.loads(first))
    assert p.read_bytes() == first


def test_two_writers_only_touched_lines_change(tmp_path: Path) -> None:
    """check-env 寫 → inventory 寫 dailyInstall → check-env 再寫（只有 createdUtc 變）。"""
    p = tmp_path / "baseline.json"
    kept = bio.update_sections(p, CHECK_ENV, ensure_null=("assetRipper",))
    assert kept == []
    s1 = p.read_text(encoding="utf-8")

    kept = bio.update_sections(p, {"dailyInstall": DAILY})
    assert kept == [*CHECK_ENV, "assetRipper"]
    s2 = p.read_text(encoding="utf-8")
    changes = _changed_lines(s1, s2)
    # 只有新增 dailyInstall 的行；原本最後一行 assetRipper 因 JSON 語法多一個逗號，是唯一被改的既有行
    assert [l for l in changes if l.startswith("-")] == ['-  "assetRipper": null']
    assert '+  "assetRipper": null,' in changes
    assert any('"dailyInstall"' in l for l in changes)
    assert not any(k in l for l in changes for k in ('"createdUtc"', '"tools"', '"git"'))

    again = {**CHECK_ENV, "createdUtc": "2026-11-06T02:00:00Z"}
    kept = bio.update_sections(p, again, ensure_null=("assetRipper",))
    assert kept == ["assetRipper", "dailyInstall"]
    s3 = p.read_text(encoding="utf-8")
    assert _changed_lines(s2, s3) == [
        '-  "createdUtc": "2026-11-06T00:00:00Z",', '+  "createdUtc": "2026-11-06T02:00:00Z",']

    inv_again = {**DAILY, "inventoriedUtc": "2026-11-06T03:00:00Z"}
    bio.update_sections(p, {"dailyInstall": inv_again})
    s4 = p.read_text(encoding="utf-8")
    assert _changed_lines(s3, s4) == [
        '-    "inventoriedUtc": "2026-11-06T01:00:00Z",', '+    "inventoriedUtc": "2026-11-06T03:00:00Z",']


def test_update_keeps_other_blocks_and_array_shapes(tmp_path: Path) -> None:
    p = tmp_path / "baseline.json"
    other = {"assetRipper": {"version": "1.0", "settings": {"a": [1]}}, "otherToolBlock": {"x": []}}
    bio.write(p, {**CHECK_ENV, **other, "dailyInstall": DAILY})
    bio.update_sections(p, {**CHECK_ENV, "itemsJsonSha256": "c" * 64}, ensure_null=("assetRipper",))
    doc = json.loads(p.read_text(encoding="utf-8"))
    assert doc["assetRipper"] == other["assetRipper"]          # ensure_null 不覆蓋既有值
    assert doc["otherToolBlock"] == {"x": []}
    assert doc["dailyInstall"] == DAILY
    assert doc["itemsJsonSha256"] == "c" * 64


def test_cli_update_and_errors(tmp_path: Path, capsys) -> None:
    p = tmp_path / "baseline.json"
    payload = tmp_path / "payload.json"
    payload.write_text(json.dumps(CHECK_ENV), encoding="utf-8")
    assert bio.main(["update", "--baseline", str(p), "--payload", str(payload), "--ensure-null", "assetRipper"]) == 0
    assert "kept: " in capsys.readouterr().out
    assert json.loads(p.read_text(encoding="utf-8"))["assetRipper"] is None

    bad = tmp_path / "bad.json"
    bad.write_text("{not json", encoding="utf-8")
    before = p.read_bytes()
    assert bio.main(["update", "--baseline", str(bad), "--payload", str(payload)]) == 2
    assert bio.main(["update", "--baseline", str(p), "--payload", str(bad)]) == 2
    assert p.read_bytes() == before
    arr = tmp_path / "arr.json"
    arr.write_text("[1]", encoding="utf-8")
    assert bio.main(["update", "--baseline", str(p), "--payload", str(arr)]) == 2
    assert bio.main(["reformat", "--baseline", str(tmp_path / "missing.json")]) == 2
    assert bio.main(["bogus"]) == 2


def test_reformat_preserves_content(tmp_path: Path) -> None:
    p = tmp_path / "baseline.json"
    doc = {**CHECK_ENV, "dailyInstall": DAILY}
    # 舊格式：PowerShell 風格縮排＋BOM＋CRLF
    p.write_bytes(b"\xef\xbb\xbf" + json.dumps(doc, indent=4, ensure_ascii=True).replace("\n", "\r\n").encode())
    assert bio.main(["reformat", "--baseline", str(p)]) == 0
    text = p.read_text(encoding="utf-8")
    assert json.loads(text) == doc and text == bio.dumps(doc)
    assert bio.reformat(p) is False                       # 再跑一次不改寫
