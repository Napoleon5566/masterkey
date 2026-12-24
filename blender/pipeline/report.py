"""Machine-readable build report (written even when the build fails)."""
from __future__ import annotations

import json
import time
from pathlib import Path
from typing import Any


class BuildReport:
    def __init__(self) -> None:
        self.started = time.time()
        self.steps: list[dict[str, Any]] = []
        self.warnings: list[str] = []
        self.measurements: dict[str, Any] = {}
        self.status = "running"
        self.error: dict[str, Any] | None = None

    def step(self, step_name: str, **details: Any) -> None:
        self.steps.append({"step": step_name, "t": round(time.time() - self.started, 3), **details})

    def warn(self, msg: str) -> None:
        self.warnings.append(msg)

    def fail(self, step: str, exc: Exception, exit_code: int) -> None:
        self.status = "failed"
        self.error = {"step": step, "type": type(exc).__name__, "message": str(exc), "exit_code": exit_code}

    def succeed(self) -> None:
        self.status = "ok"

    def to_dict(self) -> dict[str, Any]:
        return {
            "status": self.status,
            "duration_s": round(time.time() - self.started, 3),
            "error": self.error,
            "warnings": self.warnings,
            "measurements": self.measurements,
            "steps": self.steps,
        }

    def write(self, path: Path) -> None:
        path.parent.mkdir(parents=True, exist_ok=True)
        tmp = path.with_suffix(path.suffix + ".tmp")
        tmp.write_text(json.dumps(self.to_dict(), indent=2, ensure_ascii=False), encoding="utf-8")
        tmp.replace(path)  # atomic: never leave a half-written report
