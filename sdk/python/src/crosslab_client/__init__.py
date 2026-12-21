"""Client for CrossLab: start browser and Android sessions, collect evidence and report test runs.

The browsers and devices themselves are driven with Selenium, Playwright or Appium, using the address that starting a
session returns.
"""

from . import models
from ._async import AsyncCrossLab, AsyncRunningSession
from ._common import __version__
from ._sync import CrossLab, RunningSession
from .errors import (
    CrossLabApiError,
    CrossLabAuthenticationError,
    CrossLabConflictError,
    CrossLabConnectionError,
    CrossLabError,
    CrossLabNotFoundError,
    CrossLabPermissionError,
    CrossLabRateLimitError,
    CrossLabSessionError,
    CrossLabValidationError,
)

__all__ = [
    "AsyncCrossLab",
    "AsyncRunningSession",
    "CrossLab",
    "CrossLabApiError",
    "CrossLabAuthenticationError",
    "CrossLabConflictError",
    "CrossLabConnectionError",
    "CrossLabError",
    "CrossLabNotFoundError",
    "CrossLabPermissionError",
    "CrossLabRateLimitError",
    "CrossLabSessionError",
    "CrossLabValidationError",
    "RunningSession",
    "__version__",
    "models",
]
