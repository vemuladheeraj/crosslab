"""Errors. Messages never contain keys, tokens or session addresses."""

from __future__ import annotations

from .models import Session


class CrossLabError(Exception):
    """Anything that goes wrong when talking to CrossLab. Catch a derived class to handle one kind of problem."""


class CrossLabConnectionError(CrossLabError):
    """CrossLab could not be reached, or did not answer in time."""


class CrossLabSessionError(CrossLabError):
    """A session ended before it could be used, or was not ready in time."""

    def __init__(self, message: str, session: Session) -> None:
        super().__init__(message)
        self.session = session


class CrossLabApiError(CrossLabError):
    """CrossLab answered with an error."""

    def __init__(
        self,
        status_code: int,
        message: str,
        errors: dict[str, list[str]] | None = None,
        trace_id: str | None = None,
        retry_after: float | None = None,
    ) -> None:
        super().__init__(message)
        self.status_code = status_code
        self.errors = errors or {}
        """What is wrong with each field of the request. Empty unless the status is 400."""
        self.trace_id = trace_id
        """Finds the request in the server's log."""
        self.retry_after = retry_after
        """Seconds to wait, if CrossLab said so."""


class CrossLabValidationError(CrossLabApiError):
    """The request is not valid; see ``errors``."""


class CrossLabAuthenticationError(CrossLabApiError):
    """The key is wrong, revoked or expired, or the sign-in has ended."""


class CrossLabPermissionError(CrossLabApiError):
    """The credential is valid but lacks the permission or scope."""


class CrossLabNotFoundError(CrossLabApiError):
    """It does not exist, or this credential may not see it."""


class CrossLabConflictError(CrossLabApiError):
    """The current state does not allow the change."""


class CrossLabRateLimitError(CrossLabApiError):
    """Too many requests, or a limit on sessions is reached. See ``retry_after``."""


BY_STATUS: dict[int, type[CrossLabApiError]] = {
    400: CrossLabValidationError,
    401: CrossLabAuthenticationError,
    403: CrossLabPermissionError,
    404: CrossLabNotFoundError,
    409: CrossLabConflictError,
    429: CrossLabRateLimitError,
}
