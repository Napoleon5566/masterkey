"""export an authored part from its .blend.

Usage:
  & $env:MK_BLENDER_EXE -b art/authored/<part>.blend -P tools/export_authored.py -- --out art/authored/export/<part>.fbx

Exit codes: 0 OK, 4 validation failed, 6 export failed.
"""
import argparse
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "blender"))

from pipeline.authored import export_part  # noqa: E402
from pipeline.errors import PipelineError  # noqa: E402


def main() -> int:
    argv = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else []
    parser = argparse.ArgumentParser(prog="export_authored")
    parser.add_argument("--out", required=True, type=Path)
    args = parser.parse_args(argv)
    try:
        export_part(args.out.resolve())
    except PipelineError as exc:
        print(f"[masterkey-build] FAILED at {exc.step}: {exc}", file=sys.stderr)
        return exc.exit_code
    print(f"[masterkey-build] exported {args.out}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
