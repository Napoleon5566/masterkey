"""tools/gen-id.py 的單元測試。只用 tmp_path，不碰 SPT 安裝。

執行：& .venv\\Scripts\\python.exe -m pytest tools/ci/tests
"""
from __future__ import annotations

import importlib.util
import json
import re
import sys
from pathlib import Path

_SPEC = importlib.util.spec_from_file_location("gen_id", Path(__file__).resolve().parents[2] / "gen-id.py")
gen = importlib.util.module_from_spec(_SPEC)
sys.modules["gen_id"] = gen
_SPEC.loader.exec_module(gen)


def test_generates_valid_unique_ids():
    out = gen.generate(["A", "B", "C"], set(), 1_800_000_000)
    assert list(out) == ["A", "B", "C"]
    assert len(set(out.values())) == 3
    assert all(re.fullmatch("[0-9a-f]{24}", v) for v in out.values())


def test_skips_taken_ids(monkeypatch):
    seq = iter(["a" * 24, "a" * 24, "b" * 24])
    monkeypatch.setattr(gen, "new_id", lambda now: next(seq))
    assert gen.generate(["X"], {"a" * 24}, 0) == {"X": "b" * 24}


def test_cli(tmp_path: Path, capsys):
    items = tmp_path / gen.ITEMS
    items.parent.mkdir(parents=True)
    items.write_text(json.dumps({"c" * 24: {}}), encoding="utf-8")
    assert gen.main(["--spt-root", str(tmp_path), "--names", "Masterkey"]) == gen.EXIT_OK
    assert 'public const string Masterkey = "' in capsys.readouterr().out
    assert gen.main(["--spt-root", str(tmp_path), "--names", "bad-name"]) == gen.EXIT_ARGS
    assert gen.main(["--spt-root", str(tmp_path), "--names", "A", "A"]) == gen.EXIT_ARGS
    assert gen.main(["--spt-root", str(tmp_path / "x"), "--names", "A"]) == gen.EXIT_ARGS
