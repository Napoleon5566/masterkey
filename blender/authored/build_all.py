"""Generate every authored part, headless.

Usage (repo root):
  & $env:MK_BLENDER_EXE -b -P blender/authored/build_all.py

Writes art/authored/<part>.blend, art/authored/export/<part>.fbx and inspection.json.
Exit codes: 0 OK, 4 validation failed, 6 export failed.
"""
import sys
from pathlib import Path

REPO = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(REPO / "blender"))

from authored.common import save  # noqa: E402
from authored.parts import PARTS  # noqa: E402
from pipeline.authored import export_part  # noqa: E402
from pipeline.errors import PipelineError  # noqa: E402


def main() -> int:
    out = REPO / "art" / "authored"
    try:
        for name, build in PARTS.items():
            build()
            save(name, out)
            export_part(out / "export" / f"{name}.fbx")
    except PipelineError as exc:
        print(f"[masterkey-build] FAILED at {exc.step}: {exc}", file=sys.stderr)
        return exc.exit_code
    print(f"[masterkey-build] built {len(PARTS)} authored parts")
    return 0


if __name__ == "__main__":
    sys.exit(main())
