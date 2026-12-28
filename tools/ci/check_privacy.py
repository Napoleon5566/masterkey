"""個人資訊檢查：要推送或發佈的內容不得帶有開發電腦的路徑、帳號或 email。

檢查的內容：
  - git（預設）：HEAD、所有本機分支與 tag 可到達的每個檔案版本，以及 commit／tag 本身（作者、訊息）。
    也就是推送後別人拿得到的全部內容，包含歷史。
  - --files：指定的檔案（例如發佈 zip）。
每份內容都會展開後再比對：zip、gzip、zstd、內嵌的 zlib 資料（FBX、PNG）、Unity bundle（需要 UnityPy）。
每個字詞都以 UTF-8、UTF-16LE、UTF-16BE 比對，不分大小寫。

比對的字詞在執行時從本機取得，不寫在 repo 裡：
  - repo 的絕對路徑與它的上層資料夾、完整的使用者資料夾路徑（兩種斜線）
  - 使用者名稱、電腦名稱（整個字比對，避免和帳號名稱之類的長字串誤判）
  - git 的 user.email（repo 與全域；GitHub noreply 地址除外）
  - local.settings.json 的 privateTerms（自己的其他資訊，例如本名；這個檔案不提交）
另外以規則找出：任何 <磁碟>:\\Users\\<名稱>、/home/<名稱>、/Users/<名稱> 形式的路徑，與一般 email
（noreply、example、invalid、test 網域除外）。誤判可在 local.settings.json 的 privacyAllow 列出原字串。

結束碼：0 乾淨 / 1 找到個人資訊 / 2 有內容無法展開（例如缺 UnityPy 或 zstandard）或參數錯誤。
用法（repo 根目錄）：
  & .venv\\Scripts\\python.exe tools/ci/check_privacy.py               推送前，檢查 git 內容
  & .venv\\Scripts\\python.exe tools/ci/check_privacy.py --files <zip>  發佈前，檢查發佈包
"""
from __future__ import annotations

import argparse
import getpass
import gzip
import io
import json
import os
import platform
import re
import subprocess
import sys
import zipfile
import zlib
from dataclasses import dataclass, field
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
ENCODINGS = ("utf-8", "utf-16-le", "utf-16-be")
SAFE_EMAIL = re.compile(r"^no-?reply@|@(users\.noreply\.github\.com|(?:[\w-]+\.)*(example\.(com|org|net)|invalid|test|localhost))$", re.I)
PLACEHOLDER_NAMES = {"public", "default", "default user", "all users", "user", "username", "name", "you", "yourname",
                     "<user>", "<name>", "%username%", "$env:username", "runneradmin", "runner", "vssadministrator"}
HOME_PATH = re.compile(rb"(?:(?<![A-Za-z])[A-Za-z]:[\\/]+(?:Users|Documents and Settings)|(?<![\w.])/home|(?<![\w.])/Users)"
                       rb"[\\/]+([^\\/\x00-\x1f\"'<>|:*?]{2,64})", re.I)
EMAIL = re.compile(rb"[A-Za-z0-9._%+-]{2,64}@(?:[A-Za-z0-9-]{2,63}\.)+[A-Za-z]{2,24}")
ZLIB_HEADER = re.compile(rb"\x78[\x01\x5e\x9c\xda]")
MAX_DEPTH = 4


@dataclass(frozen=True)
class Term:
    label: str
    text: str
    whole_word: bool = False


@dataclass
class Report:
    hits: list[str] = field(default_factory=list)
    unreadable: list[str] = field(default_factory=list)


def _git(root: Path, *args: str, data: bytes | None = None) -> bytes:
    return subprocess.run(["git", "-C", str(root), *args], input=data, capture_output=True, check=False).stdout


def _settings(root: Path) -> dict:
    path = root / "local.settings.json"
    try:
        return json.loads(path.read_text(encoding="utf-8-sig"))
    except (OSError, ValueError):
        return {}


def private_terms(root: Path) -> list[Term]:
    """本機的個人資訊字詞（執行時取得）。"""
    terms: list[Term] = []

    def add_path(label: str, p: Path, parents: bool) -> None:
        p = p.resolve()
        while len(p.parts) > 1:  # 不含磁碟根目錄本身
            for s in {str(p), p.as_posix()}:
                terms.append(Term(label, s))
            if not parents:
                break
            p = p.parent

    add_path("repo path", root, parents=True)
    add_path("home folder", Path.home(), parents=False)  # 只比對完整路徑；C:\Users 這類上層每台電腦都有
    for label, value in (("user name", getpass.getuser()), ("computer name", os.environ.get("COMPUTERNAME") or platform.node())):
        if value and len(value) >= 3:
            terms.append(Term(label, value, whole_word=True))
    for scope in ((), ("--global",)):
        email = _git(root, "config", *scope, "user.email").decode("utf-8", "replace").strip()
        if email and not SAFE_EMAIL.search(email):
            terms.append(Term("git email", email))
    for extra in _settings(root).get("privateTerms", []) or []:
        if isinstance(extra, str) and len(extra) >= 3:
            terms.append(Term("private term", extra))
    unique = {(t.label, t.text.lower(), t.whole_word): t for t in terms}
    return list(unique.values())


def _encoded(text: str) -> list[tuple[str, bytes]]:
    return [(enc, text.encode(enc).lower()) for enc in ENCODINGS]


def _text_views(data: bytes) -> list[bytes]:
    """原始位元組，加上 UTF-16 兩種位元組序、兩種對齊轉成的 UTF-8，讓規則比對也能看到寬字元字串。"""
    views = [data]
    for off in (0, 1):
        chunk = data[off:len(data) - (len(data) - off) % 2]
        for enc in ("utf-16-le", "utf-16-be"):
            views.append(chunk.decode(enc, "replace").encode("utf-8", "replace"))
    return views


def _is_word_char(b: int) -> bool:
    return chr(b).isalnum() or b == ord("_")


def _match_term(low: bytes, needle: bytes, enc: str, whole_word: bool) -> int:
    step = 1 if enc == "utf-8" else 2
    i = low.find(needle)
    while i != -1:
        if not whole_word:
            return i
        before = low[i - step] if i >= step else 0
        after = low[i + len(needle) + (step - 1 if enc == "utf-16-be" else 0)] if i + len(needle) < len(low) else 0
        if enc == "utf-16-be":
            before = low[i - 1] if i >= 1 else 0
        if not (_is_word_char(before) or _is_word_char(after)):
            return i
        i = low.find(needle, i + 1)
    return -1


def scan_bytes(data: bytes, terms: list[Term], allow: set[str]) -> list[str]:
    """單一內容（不展開）裡找到的個人資訊，每筆是「種類: 字串」。"""
    found: list[str] = []
    low = data.lower()
    for t in terms:
        for enc, needle in _encoded(t.text):
            if needle and _match_term(low, needle, enc, t.whole_word) != -1:
                found.append(f"{t.label}: {t.text} ({enc})")
                break
    for view in _text_views(data):
        for m in HOME_PATH.finditer(view):
            name = m.group(1).decode("utf-8", "replace").strip().rstrip(".")
            whole = m.group(0).decode("utf-8", "replace")
            if name.lower() not in PLACEHOLDER_NAMES and whole not in allow and name not in allow:
                found.append(f"home path: {whole}")
        for m in EMAIL.finditer(view):
            email = m.group(0).decode("ascii", "replace")
            if not SAFE_EMAIL.search(email) and email not in allow:
                found.append(f"email: {email}")
    return sorted(set(found))


def expand(data: bytes, label: str, report: Report, depth: int = 0):
    """產生 (標籤, 內容)：原內容與其中能展開的每一層。"""
    yield label, data
    if depth >= MAX_DEPTH or len(data) < 8:
        return
    head = data[:8]
    try:
        if head[:2] == b"\x1f\x8b":
            yield from expand(gzip.decompress(data), f"{label} > gzip", report, depth + 1)
        elif head[:4] == b"\x28\xb5\x2f\xfd":
            try:
                import zstandard
            except ImportError:
                report.unreadable.append(f"{label}: zstd data, install zstandard to inspect it")
            else:
                inner = zstandard.ZstdDecompressor().stream_reader(io.BytesIO(data)).read()
                yield from expand(inner, f"{label} > zstd", report, depth + 1)
        elif head[:4] == b"PK\x03\x04":
            with zipfile.ZipFile(io.BytesIO(data)) as z:
                if z.comment:
                    yield f"{label} > zip comment", z.comment
                for info in z.infolist():
                    yield f"{label} > {info.filename} (name)", info.filename.encode("utf-8")
                    if not info.is_dir():
                        yield from expand(z.read(info), f"{label} > {info.filename}", report, depth + 1)
        elif head[:7] == b"UnityFS" or head[:8] in (b"UnityWeb", b"UnityRaw"):
            yield from _unity(data, label, report)
    except (OSError, ValueError, EOFError, zipfile.BadZipFile, zlib.error) as e:
        report.unreadable.append(f"{label}: cannot expand ({e})")
    if depth < 2:
        for m in ZLIB_HEADER.finditer(data):
            try:
                inner = zlib.decompressobj().decompress(data[m.start():])
            except zlib.error:
                continue
            if len(inner) >= 16:
                yield from expand(inner, f"{label} > zlib@{m.start()}", report, depth + 1)


def _unity(data: bytes, label: str, report: Report):
    try:
        import UnityPy
    except ImportError:
        report.unreadable.append(f"{label}: Unity bundle, install UnityPy to inspect it")
        return
    env = UnityPy.load(data)
    for name in env.files:
        yield f"{label} > unity file", str(name).encode("utf-8")
    for obj in env.objects:
        try:
            yield f"{label} > {obj.type.name} {obj.path_id}", bytes(obj.get_raw_data())
        except Exception as e:  # noqa: BLE001 - 第三方解析錯誤種類不固定
            report.unreadable.append(f"{label} > object {obj.path_id}: {e}")


def git_objects(root: Path) -> list[tuple[str, str, str]]:
    """推送後可取得的物件：(sha, 種類, 顯示名稱)。"""
    listing = _git(root, "rev-list", "--objects", "--branches", "--tags", "HEAD").decode("utf-8", "replace").splitlines()
    names: dict[str, str] = {}
    for line in listing:
        sha, _, path = line.partition(" ")
        names.setdefault(sha, path)
    for line in _git(root, "for-each-ref", "--format=%(objectname)", "refs/tags").decode().split():
        names.setdefault(line, "")
    kinds = _git(root, "cat-file", "--batch-check=%(objectname) %(objecttype)", data="\n".join(names).encode()).decode().split("\n")
    out = []
    for row in kinds:
        if " " in row:
            sha, kind = row.split(" ", 1)
            out.append((sha, kind, names.get(sha) or sha[:10]))
    return out


def check(root: Path, files: list[Path] | None = None) -> Report:
    terms = private_terms(root)
    allow = {a for a in _settings(root).get("privacyAllow", []) or [] if isinstance(a, str)}
    report = Report()
    items: list[tuple[str, bytes]] = []
    if files:
        items = [(str(f), f.read_bytes()) for f in files]
    else:
        for sha, kind, name in git_objects(root):
            items.append((f"{kind} {name}", _git(root, "cat-file", kind, sha)))
    for label, data in items:
        for sub_label, sub in expand(data, label, report):
            for hit in scan_bytes(sub, terms, allow):
                report.hits.append(f"{sub_label}: {hit}")
    report.hits = sorted(set(report.hits))
    return report


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(prog="check_privacy")
    parser.add_argument("--root", type=Path, default=ROOT)
    parser.add_argument("--files", type=Path, nargs="+", help="檢查這些檔案，而不是 git 內容")
    args = parser.parse_args(argv)
    try:
        report = check(args.root.resolve(), args.files)
    except OSError as e:
        print(f"[privacy] ERROR {e}")
        return 2
    for hit in report.hits:
        print(f"  {hit}")
    for item in report.unreadable:
        print(f"  UNREADABLE {item}")
    what = "files" if args.files else "git content (all branches, tags and history)"
    if report.hits:
        print(f"[privacy] FAIL: {len(report.hits)} finding(s) in the {what}")
        return 1
    if report.unreadable:
        print(f"[privacy] ERROR: {len(report.unreadable)} item(s) could not be inspected")
        return 2
    print(f"[privacy] OK: no personal information in the {what}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
