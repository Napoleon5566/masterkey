"""Blender entry script.

    blender -b -P blender/build_masterkey.py -- --config blender/config/masterkey_build.json [--save-blend out/masterkey.blend]

Exit codes: 0 ok, 2 config, 3 import, 4 validation, 5 geometry, 6 export, 99 unexpected.
"""
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))

from pipeline.cli import main  # noqa: E402

main()
