"""check_privacy 的測試：只用虛構的名稱與路徑。

測試資料在執行時才拼接（j()），讓本檔的內容本身不會被 check_privacy 當成個人資訊。
"""
import gzip
import io
import subprocess
import sys
import zipfile
import zlib
from pathlib import Path

import pytest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import check_privacy as cp  # noqa: E402



def j(*parts: str) -> str:
    return "".join(parts)


HOME = j("Q:", "\\Users\\zed")
TERMS = [cp.Term("home folder", HOME), cp.Term("computer name", "HOSTQ", whole_word=True)]


def hits(data: bytes, allow=()) -> list[str]:
    return cp.scan_bytes(data, TERMS, set(allow))


@pytest.mark.parametrize("enc", ["utf-8", "utf-16-le", "utf-16-be"])
def test_term_is_found_in_every_encoding(enc):
    assert any("home folder" in h for h in hits(("x " + j("q:", "\\users\\ZED\\Documents")).encode(enc)))


def test_whole_word_term_ignores_longer_names():
    assert not any("computer name" in h for h in hits(b"Copyright HOSTQ5566"))
    assert any("computer name" in h for h in hits(b"built on HOSTQ today"))
    assert any("computer name" in h for h in hits("on HOSTQ.".encode("utf-16-le")))


def test_home_path_rule_skips_placeholders():
    assert any(h.startswith("home path:") for h in hits(j("C:", "\\Users\\alice\\Desktop\\a.txt").encode()))
    assert any(h.startswith("home path:") for h in hits(j("/ho", "me/bob/src").encode()))
    assert not hits(j("C:", "\\Users\\Public\\x C:", "\\Users\\<name>\\x D:\\path\\to\\SPT").encode())


def test_email_rule_skips_safe_domains_and_allow_list():
    assert any(h.startswith("email:") for h in hits(j("mail me: a.person", "@mailhost.net").encode()))
    assert not hits(j("1+someone", "@users.noreply.github.com test", "@example.invalid dev", "@example.com").encode())
    assert not hits(j("noreply", "@vendor.dev and no-reply", "@shop.dev").encode())  # not a person's mailbox
    assert not hits(j("team", "@project.org").encode(), allow=[j("team", "@project.org")])


def test_nested_content_is_expanded():
    secret = j("path ", HOME, "\\x").encode()
    buf = io.BytesIO()
    with zipfile.ZipFile(buf, "w") as z:
        z.writestr("inner/data.bin", b"head" + zlib.compress(secret) + b"tail")
        z.writestr("doc.gz", gzip.compress(secret))
    report = cp.Report()
    found = [lbl for lbl, d in cp.expand(buf.getvalue(), "pkg.zip", report) if cp.scan_bytes(d, TERMS, set())]
    assert any("inner/data.bin > zlib" in lbl for lbl in found)
    assert any("doc.gz > gzip" in lbl for lbl in found)
    assert not report.unreadable


def test_zstd_is_expanded_when_available():
    zstandard = pytest.importorskip("zstandard")
    data = zstandard.ZstdCompressor().compress(j(HOME, "\\file.blend").encode())
    report = cp.Report()
    assert any(cp.scan_bytes(d, TERMS, set()) for _, d in cp.expand(data, "a.blend", report))


def _git(repo: Path, *args: str) -> None:
    subprocess.run(["git", "-C", str(repo), *args], check=True, capture_output=True)


def _repo(tmp_path: Path, email: str) -> Path:
    repo = tmp_path / "r"
    repo.mkdir()
    _git(repo, "init", "-q")
    _git(repo, "config", "user.name", "Dev")
    _git(repo, "config", "user.email", email)
    _git(repo, "config", "core.autocrlf", "false")
    (repo / "a.txt").write_text("hello\n", encoding="utf-8")
    _git(repo, "add", "a.txt")
    _git(repo, "commit", "-q", "-m", "Add a")
    return repo


def test_git_mode_checks_history_and_commit_metadata(tmp_path):
    repo = _repo(tmp_path, "1+dev@users.noreply.github.com")
    (repo / "a.txt").write_text(j("C:", "\\Users\\alice\\notes\n"), encoding="utf-8")
    _git(repo, "commit", "-q", "-am", "Leak a path")
    (repo / "a.txt").write_text("clean\n", encoding="utf-8")
    _git(repo, "commit", "-q", "-am", "Remove it again")
    report = cp.check(repo)
    assert any("blob a.txt" in h and "home path" in h for h in report.hits)  # 舊版本仍在歷史中


def test_git_mode_flags_a_private_commit_email(tmp_path):
    repo = _repo(tmp_path, j("a.person", "@mailhost.net"))
    _git(repo, "config", "user.email", "1+dev@users.noreply.github.com")
    report = cp.check(repo)
    assert any(h.startswith("commit") and j("a.person", "@mailhost.net") in h for h in report.hits)


def test_git_mode_clean_repo(tmp_path, monkeypatch):
    repo = _repo(tmp_path, "1+dev@users.noreply.github.com")
    monkeypatch.setattr(cp, "private_terms", lambda root: TERMS)
    assert cp.check(repo).hits == []
