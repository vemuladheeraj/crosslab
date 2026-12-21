"""Answers requests the way docs/api/openapi.v1.json describes, and fails for anything it does not describe."""

from __future__ import annotations

import json
import re
from pathlib import Path
from typing import Any

import httpx

DOCUMENT = json.loads((Path(__file__).parents[3] / "docs" / "api" / "openapi.v1.json").read_text("utf-8"))


def resolve(schema: dict[str, Any]) -> dict[str, Any]:
    return DOCUMENT["components"]["schemas"][schema["$ref"].split("/")[-1]] if "$ref" in schema else schema


def types_of(schema: dict[str, Any]) -> list[str]:
    if "oneOf" in schema:
        return ["null", *(t for s in schema["oneOf"] for t in types_of(resolve(s)))]
    kind = schema["type"]
    return kind if isinstance(kind, list) else [kind]


def not_null(schema: dict[str, Any]) -> dict[str, Any]:
    schema = resolve(schema)
    return resolve(next(s for s in schema["oneOf"] if s.get("type") != "null")) if "oneOf" in schema else schema


def sample(schema: dict[str, Any]) -> Any:
    schema = not_null(schema)
    kind = next(t for t in types_of(schema) if t != "null")
    if kind == "array":
        return [sample(schema["items"])]
    if kind == "object":
        if "additionalProperties" in schema:
            return {"key": sample(schema["additionalProperties"])}
        return {name: sample(value) for name, value in schema.get("properties", {}).items()}
    if kind in ("integer", "number"):
        return 1
    if kind == "boolean":
        return True
    return {"date-time": "2026-01-02T03:04:05.1234567+00:00", "uuid": "0198c0de-1111-7222-8333-444455556666"}.get(schema.get("format", ""), "text")


def check(schema: dict[str, Any], value: Any, where: str) -> None:
    types = types_of(resolve(schema))
    if value is None:
        assert "null" in types, f"{where} may not be null"
        return
    schema = not_null(schema)
    if "array" in types:
        for item in value:
            check(schema["items"], item, f"{where}[]")
    elif "object" in types:
        for name in schema.get("required", []):
            assert name in value, f"{where}.{name} is missing"
        for name, item in value.items():
            known = schema.get("properties", {}).get(name) or schema.get("additionalProperties")
            assert known, f"{where}.{name} is not in the API"
            check(known, item, f"{where}.{name}")
    else:
        actual = {bool: ["boolean"], int: ["integer", "number"], float: ["number"], str: ["string"]}[type(value)]
        assert set(actual) & set(types), f"{where} is {type(value).__name__}, not {types}"


class Contract:
    def __init__(self) -> None:
        self.seen: set[str] = set()

    def __call__(self, request: httpx.Request) -> httpx.Response:
        path, verb = request.url.path.replace("/base", ""), request.method.lower()
        template = next(
            (p for p, verbs in DOCUMENT["paths"].items() if verb in verbs and re.fullmatch(re.sub(r"\{\w+\}", "[^/]+", p), path)), None
        )
        assert template, f"{request.method} {path} is not in the API"
        operation = DOCUMENT["paths"][template][verb]
        name = operation["operationId"]
        self.seen.add(name)
        allowed = {p["name"] for p in operation.get("parameters", []) if p["in"] == "query"}
        assert set(request.url.params) <= allowed, f"{name} has no parameters {set(request.url.params) - allowed}"
        if "security" in operation:
            assert request.headers["Authorization"].startswith("Bearer ")
        body = operation.get("requestBody", {}).get("content", {})
        if "application/json" in body and request.content:
            check(body["application/json"]["schema"], json.loads(request.content), name)
        elif body:
            assert request.content, f"{name} sends a file"
        status, response = next((int(k), v) for k, v in operation["responses"].items() if k[0] == "2")
        kind, content = next(iter(response.get("content", {}).items()), (None, None))
        if kind is None or content is None:
            return httpx.Response(status)
        if kind == "application/json":
            return httpx.Response(status, json=sample(content["schema"]))
        return httpx.Response(status, content=b"file")
