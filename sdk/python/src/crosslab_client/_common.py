"""What the blocking and the async client share: options, errors and conversion between JSON and models."""

from __future__ import annotations

import os
import re
import types
from collections.abc import Mapping
from dataclasses import fields, is_dataclass
from datetime import datetime, timezone
from functools import lru_cache
from typing import Any, TypeVar, Union, get_args, get_origin, get_type_hints
from urllib.parse import quote, urlsplit

import httpx

from .errors import BY_STATUS, CrossLabApiError, CrossLabError

__version__ = "0.2.0"
"""The version of this package. A test keeps it equal to pyproject.toml."""

T = TypeVar("T")
REPEATABLE = frozenset({429, 502, 503})
PAGE_SIZE = 200


class Options:
    """Where CrossLab is and how to sign in."""

    def __init__(self, base_url: str | None, api_key: str | None, organization_id: str | None, timeout: float, max_retries: int) -> None:
        address = base_url or os.environ.get("CROSSLAB_URL")
        if not address:
            raise CrossLabError("Give base_url or set CROSSLAB_URL to the address of CrossLab.")
        parts = urlsplit(address)
        if parts.scheme not in ("http", "https") or not parts.hostname:
            raise CrossLabError("base_url must be the http or https address of CrossLab.")
        if parts.username or parts.password:
            raise CrossLabError("base_url must not contain credentials. Use api_key.")
        self.base_url = f"{parts.scheme}://{parts.netloc}{parts.path.rstrip('/')}"
        self.origin = f"{parts.scheme}://{parts.netloc}"
        self.api_key = (api_key or os.environ.get("CROSSLAB_API_KEY") or "").strip() or None
        self.organization_id = organization_id or os.environ.get("CROSSLAB_ORGANIZATION") or None
        self.timeout = timeout
        self.max_retries = max_retries

    def __repr__(self) -> str:
        return f"Options(base_url={self.base_url!r})"


def segment(value: str) -> str:
    """One part of a path. Refuses empty ones, which would address something else."""
    if not value:
        raise ValueError("An id or name is empty.")
    return quote(str(value), safe="")


def query(values: Mapping[str, Any]) -> dict[str, str]:
    """Query parameters; None is left out."""
    result: dict[str, str] = {}
    for name, value in values.items():
        if value is None or value == "":
            continue
        result[name] = _time(value) if isinstance(value, datetime) else str(value).lower() if isinstance(value, bool) else str(value)
    return result


def _time(value: datetime) -> str:
    # A time without a zone is local, as everywhere in Python.
    return value.astimezone(timezone.utc).isoformat().replace("+00:00", "Z")


def camel(name: str) -> str:
    return re.sub(r"_([a-z0-9])", lambda m: m.group(1).upper(), name)


def encode(value: Any) -> Any:
    """A model, or anything inside one, as JSON. None is left out, because it means "not given" in requests."""
    if is_dataclass(value) and not isinstance(value, type):
        return {camel(f.name): encode(v) for f in fields(value) if (v := getattr(value, f.name)) is not None}
    if isinstance(value, datetime):
        return _time(value)
    if isinstance(value, Mapping):
        return {k: encode(v) for k, v in value.items()}
    if isinstance(value, (list, tuple)):
        return [encode(v) for v in value]
    return value


def body(**values: Any) -> dict[str, Any]:
    """A request body from keyword arguments; None is left out."""
    return {camel(k): encode(v) for k, v in values.items() if v is not None}


@lru_cache(maxsize=None)
def _hints(cls: type) -> dict[str, Any]:
    return get_type_hints(cls)


def decode(kind: Any, value: Any) -> Any:
    """JSON as the given type. Fields this version does not know are ignored, so that newer servers keep working."""
    if value is None:
        return None
    origin = get_origin(kind)
    if origin in (types.UnionType, Union):
        return decode(next(a for a in get_args(kind) if a is not type(None)), value)
    if origin is list:
        return [decode(get_args(kind)[0], v) for v in value]
    if origin is dict:
        return {k: decode(get_args(kind)[1], v) for k, v in value.items()}
    if kind is datetime:
        return _parse_time(value)
    if isinstance(kind, type) and is_dataclass(kind):
        if not isinstance(value, Mapping):
            raise TypeError("An object was expected.")
        hints = _hints(kind)
        given = {f.name: decode(hints[f.name], value[camel(f.name)]) for f in fields(kind) if camel(f.name) in value}
        return kind(**given)
    return value


def _parse_time(text: str) -> datetime:
    # Before 3.11, fromisoformat accepts neither "Z" nor seven decimals.
    match = re.fullmatch(r"(.*?)(\.\d+)?(Z|[+-]\d\d:\d\d)", text)
    if match is None:
        raise ValueError("Not a time.")
    fraction = (match.group(2) or "")[:7]
    return datetime.fromisoformat(match.group(1) + (fraction.ljust(7, "0") if fraction else "") + ("+00:00" if match.group(3) == "Z" else match.group(3)))


def parse(kind: Any, response: httpx.Response) -> Any:
    try:
        return decode(kind, response.json())
    except (ValueError, TypeError, AttributeError) as error:
        raise CrossLabError(
            "The answer is not from the CrossLab API, or from a version this package does not support. "
            "Check the address, any proxy in front of it, and the version."
        ) from error


def retry_after(response: httpx.Response) -> float | None:
    try:
        return min(max(float(response.headers["Retry-After"]), 0.0), 60.0)
    except (KeyError, ValueError):
        return None


def problem(response: httpx.Response) -> CrossLabApiError:
    """The error for a response, whose body has been read."""
    message: str | None = None
    trace_id: str | None = None
    errors: dict[str, list[str]] = {}
    try:
        data = response.json()
        if isinstance(data, dict):
            message = data.get("detail") or data.get("title")
            trace_id = data.get("traceId")
            if isinstance(data.get("errors"), dict):
                errors = data["errors"]
                message = " ".join(m for messages in errors.values() for m in messages) or message
    except ValueError:
        pass  # Not from CrossLab, for example the error page of a proxy. The status still says what happened.
    cls = BY_STATUS.get(response.status_code, CrossLabApiError)
    return cls(
        response.status_code, message or f"CrossLab answered with status {response.status_code}.", errors, trace_id, retry_after(response)
    )


def check_compatible(server: str) -> None:
    def numbers(version: str) -> tuple[int, int]:
        major, minor = version.split(".")[:2]
        return int(major), int(minor)

    (own, own_minor), (theirs, their_minor) = numbers(__version__), numbers(server)
    if own != theirs or their_minor < own_minor:
        raise CrossLabError(
            f"crosslab-client {__version__} does not support CrossLab {server}. Use the package version that matches it."
        )
