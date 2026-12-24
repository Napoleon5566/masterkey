"""Error types. Each carries a stable exit code so CI can tell failures apart."""


class PipelineError(Exception):
    exit_code = 1
    step = "unknown"

    def __init__(self, message: str, step: str | None = None):
        super().__init__(message)
        if step:
            self.step = step


class ConfigError(PipelineError):
    exit_code = 2
    step = "config"


class InputError(PipelineError):
    exit_code = 3
    step = "import"


class ValidationError(PipelineError):
    exit_code = 4
    step = "validate"


class GeometryError(PipelineError):
    exit_code = 5
    step = "geometry"


class ExportError(PipelineError):
    exit_code = 6
    step = "export"
