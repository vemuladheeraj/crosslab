from __future__ import annotations

import asyncio
import re
import time
from collections.abc import Callable
from datetime import datetime, timedelta, timezone
from pathlib import Path
from typing import Any

import httpx
import pytest

import crosslab_client as sdk
from crosslab_client import AsyncCrossLab, CrossLab, models
from tests.contract import Contract, sample

NOW = datetime.now(timezone.utc)


@pytest.fixture(autouse=True)
def _no_environment(monkeypatch: pytest.MonkeyPatch) -> None:
    for name in ("CROSSLAB_URL", "CROSSLAB_API_KEY", "CROSSLAB_ORGANIZATION"):
        monkeypatch.delenv(name, raising=False)


def client(handler: Callable[[httpx.Request], httpx.Response], **options: Any) -> CrossLab:
    options = {"base_url": "https://lab.example", "api_key": "clk_secret", **options}
    return CrossLab(http_client=httpx.Client(transport=httpx.MockTransport(handler)), **options)


def scripted(*answers: httpx.Response | Callable[[httpx.Request], httpx.Response], **options: Any) -> tuple[CrossLab, list[httpx.Request]]:
    requests: list[httpx.Request] = []

    def handle(request: httpx.Request) -> httpx.Response:
        requests.append(request)
        answer = answers[len(requests) - 1]
        return answer(request) if callable(answer) else answer

    return client(handle, **options), requests


def session(**changes: Any) -> dict[str, Any]:
    empty = {"id": "s1", "state": "Queued", "endedAt": None, "failureReason": None}
    return {**sample({"$ref": "#/x/SessionDto"}), **empty, **changes}


def created() -> dict[str, Any]:
    return {"session": session(), "accessToken": "hidden-token", "webDriverUrl": "https://u:hidden-token@h/wd/hub", "playwrightUrl": None}


def test_every_operation_matches_the_api_document(tmp_path: Path) -> None:
    contract = Contract()
    c = client(contract, base_url="https://lab.example/base/", organization_id="0198c0de-1111-7222-8333-444455556666")
    apk = tmp_path / "app.apk"
    apk.write_bytes(b"PK")
    assert c.server_info().version == "text"
    assert c.diagnostics().checks[0].area == "text"
    c.auth.sign_in("a@example.test", "password")
    c.auth.current()
    c.auth.sign_out()
    c.organizations.list(), c.organizations.current(), c.organizations.create("O"), c.organizations.members()
    c.projects.list(), c.projects.create("P", description="d"), c.projects.update("p", models.SaveProjectRequest("P", archived=True))
    c.api_keys.list(), c.api_keys.create("k", ["runs:view"], expires_in_days=30), c.api_keys.revoke("k")
    c.environments.list(), c.environments.devices()
    c.templates.list(), c.templates.get("t@2"), c.templates.versions("t"), c.templates.delete("t")
    settings = models.SessionSettings(locale="de-DE", variables={"SE_SCREEN_DPI": "96"})
    c.templates.save("t", models.SaveTemplateRequest("chrome", settings=settings))
    c.nodes.list(), c.nodes.get("n"), c.nodes.create_pairing_code(), c.nodes.drain("n"), c.nodes.resume("n")
    c.reservations.list(), c.reservations.create("n", NOW, NOW + timedelta(hours=1), avd_name="pixel"), c.reservations.cancel("r")
    c.sessions.list(state="Ready", browser="chrome", engine="Selenium", test_run_id="r", project_id="p", before=NOW, limit=5)
    assert c.sessions.get("s").configuration is not None
    c.sessions.events("s"), c.sessions.stop("s"), c.sessions.screenshot("s"), c.sessions.set_network_profile("s", None)
    c.sessions.create(template="t", tags=["a"], timeout_minutes=5, cpu=1.5, settings=models.SessionSettings(800, 600))
    c.android.install_app("s", apk), c.android.launch_app("s", "com.a"), c.android.terminate_app("s", "com.a")
    c.android.get_app("s", "com.a"), c.android.uninstall_app("s", "com.a"), c.android.device("s"), c.android.capture_logcat("s", 100)
    c.android.change_device("s", models.AndroidDeviceSettingsRequest(rotation=90, latitude=1.5, longitude=2.0))
    c.artifacts.list("s"), c.artifacts.list_recent(kind="Video", before=NOW, limit=5), c.artifacts.upload("s", "PlaywrightTrace", "t.zip", b"PK")
    c.artifacts.download("s", "a", tmp_path / "file")
    assert (tmp_path / "file").read_bytes() == b"file"
    with pytest.raises(FileExistsError):
        c.artifacts.download("s", "a", tmp_path / "file")
    c.runs.list(status="Failed", branch="main", search="x", project_id="p", limit=5)
    c.runs.get("r"), c.runs.create("R", tags=[]), c.runs.complete("r", "Completed", "ok"), c.runs.compare("a", "b")
    c.runs.import_results("r", b"<testsuite/>", file_name="a b.xml", format="junit")
    c.runs.results("r", outcome="Failed", category="Timeout", search="x", offset=1, limit=2)
    assert len(contract.seen) == 55


def test_values_become_python_types_and_unknown_fields_are_ignored() -> None:
    c, _ = scripted(httpx.Response(200, json=session(createdAt="2026-01-02T03:04:05.1234567Z", somethingNew={"a": 1})))
    found = c.sessions.get("s1")
    assert found.created_at == datetime(2026, 1, 2, 3, 4, 5, 123456, timezone.utc)
    assert isinstance(found.android, models.AndroidSessionInfo)
    assert found.ended_at is None


def test_reads_are_repeated_after_a_limit_but_changes_are_not() -> None:
    limited = httpx.Response(429, json={"detail": "The session limit is reached.", "traceId": "t1"}, headers={"Retry-After": "0"})
    c, requests = scripted(limited, httpx.Response(200, json=[]), limited)
    assert c.projects.list() == []
    with pytest.raises(sdk.CrossLabRateLimitError, match="session limit") as error:
        c.sessions.create("chrome")
    assert (error.value.status_code, error.value.trace_id, error.value.retry_after, len(requests)) == (429, "t1", 0.0, 3)


def test_each_status_has_its_own_error() -> None:
    kinds = {
        401: sdk.CrossLabAuthenticationError, 403: sdk.CrossLabPermissionError, 404: sdk.CrossLabNotFoundError,
        409: sdk.CrossLabConflictError, 500: sdk.CrossLabApiError,
    }  # fmt: skip
    for status, kind in kinds.items():
        with pytest.raises(kind):
            scripted(httpx.Response(status, text="<html>"))[0].sessions.get("x")
    with pytest.raises(sdk.CrossLabValidationError, match=re.escape("Bad mode. Bad CPU.")) as error:
        scripted(httpx.Response(400, json={"errors": {"Mode": ["Bad mode."], "Cpu": ["Bad CPU."]}}))[0].sessions.get("x")
    assert error.value.errors["Cpu"] == ["Bad CPU."]
    for unexpected in (httpx.Response(200, text="<html>"), httpx.Response(200, json={"a": 1})):
        with pytest.raises(sdk.CrossLabError, match="not from the CrossLab API"):
            scripted(unexpected)[0].sessions.get("x")
    with pytest.raises(ValueError):
        scripted()[0].sessions.stop("")


def test_failures_and_logging_never_show_the_key_or_an_address() -> None:
    with CrossLab("http://127.0.0.1:1", "clk_secret", max_retries=0) as offline, pytest.raises(sdk.CrossLabConnectionError) as error:
        offline.projects.list()
    c, _ = scripted(httpx.Response(201, json=created()), httpx.Response(200, json=session(state="Ready")), httpx.Response(200, json=session()))
    with c.sessions.start("chrome") as running:
        text = f"{error.value!r} {error.value} {c!r} {running!r} {running} {c._transport.options!r}"
        assert running.web_driver_url == created()["webDriverUrl"]
        assert running.report_line == "crosslab-session: s1"
    assert "clk_secret" not in text and "hidden-token" not in text


def test_a_session_that_fails_to_start_is_stopped_and_explained() -> None:
    failed = session(state="StartupFailed", endedAt="2026-01-01T00:00:00Z", failureReason="no image")
    c, requests = scripted(httpx.Response(201, json=created()), httpx.Response(200, json=failed), httpx.Response(200, json=failed))
    with pytest.raises(sdk.CrossLabSessionError, match="no image") as error:
        c.sessions.start("chrome")
    assert error.value.session.state == "StartupFailed"
    assert requests[-1].url.path == "/api/v1/sessions/s1/stop"
    with pytest.raises(sdk.CrossLabSessionError, match="not ready after 0 seconds; it is Queued"):
        scripted(httpx.Response(200, json=session()))[0].sessions.wait_until_ready("s1", 0)


def test_lists_are_read_page_by_page() -> None:
    page = [session(id=f"s{i}", createdAt=f"2026-01-01T00:00:00.{999 - i:03}Z") for i in range(200)]

    def last(request: httpx.Request) -> httpx.Response:
        assert request.url.params["before"] == "2026-01-01T00:00:00.800000Z"
        return httpx.Response(200, json=[session()])

    assert len(list(scripted(httpx.Response(200, json=page), last)[0].sessions.list_all(state="Completed"))) == 201


def sign_in(token: str) -> dict[str, Any]:
    return {**sample({"$ref": "#/x/SignInResponse"}), "accessToken": token, "refreshToken": f"r-{token}"}


def test_async_client_renews_a_sign_in_once_for_parallel_requests() -> None:
    refreshes: list[bytes] = []

    async def handle(request: httpx.Request) -> httpx.Response:
        await asyncio.sleep(0.01)
        if request.url.path.endswith("/refresh"):
            refreshes.append(request.content)
            return httpx.Response(200, json=sign_in("new"))
        return httpx.Response(200, json=[]) if request.headers.get("Authorization") == "Bearer new" else httpx.Response(401)

    async def run() -> list[str | None]:
        stored: list[str | None] = []
        async with AsyncCrossLab("https://lab.example", http_client=httpx.AsyncClient(transport=httpx.MockTransport(handle))) as c:
            old = models.SignInResponse(sample({"$ref": "#/x/UserDto"}), NOW + timedelta(hours=1), NOW, "old", "r-old")
            c.auth.resume(old, lambda renewed: stored.append(renewed.access_token))
            await asyncio.gather(c.projects.list(), c.nodes.list(), c.runs.list())
        return stored

    assert asyncio.run(run()) == ["new"]
    assert len(refreshes) == 1 and b"r-old" in refreshes[0]


def test_cancelling_a_start_stops_the_session() -> None:
    paths: list[str] = []

    def handle(request: httpx.Request) -> httpx.Response:
        paths.append(request.url.path)
        return httpx.Response(200, json=created() if request.url.path.endswith("/sessions") else session())

    async def run() -> None:
        async with AsyncCrossLab("https://lab.example", "k", http_client=httpx.AsyncClient(transport=httpx.MockTransport(handle))) as c:
            with pytest.raises(asyncio.TimeoutError):
                await asyncio.wait_for(c.sessions.start("chrome"), 0.2)

    started = time.monotonic()
    asyncio.run(run())
    assert paths[-1].endswith("/stop") and time.monotonic() - started < 2


def test_options_are_checked_and_versions_agree(monkeypatch: pytest.MonkeyPatch) -> None:
    with pytest.raises(sdk.CrossLabError, match="CROSSLAB_URL"):
        CrossLab()
    for address in ("https://u:p@h", "ftp://h", "lab.example"):
        with pytest.raises(sdk.CrossLabError, match="base_url"):
            CrossLab(address)
    monkeypatch.setenv("CROSSLAB_URL", "https://lab.example/")
    assert repr(CrossLab()) == "<CrossLab https://lab.example>"
    project = (Path(__file__).parents[1] / "pyproject.toml").read_text("utf-8")
    assert f'version = "{sdk.__version__}"' in project

    def ensure(version: str) -> None:
        scripted(httpx.Response(200, json={**sample({"$ref": "#/x/SystemInfoDto"}), "version": version}))[0].ensure_compatible()

    ensure(f"{sdk.__version__}+abc"), ensure("0.99.0")
    for version in ("0.1.0", "1.0.0"):
        with pytest.raises(sdk.CrossLabError, match="does not support"):
            ensure(version)
