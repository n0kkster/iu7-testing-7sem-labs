#!/usr/bin/env python3
import argparse
import json
import time
import urllib.error
import urllib.request
from datetime import datetime


def request(url, data=None, token=None):
    headers = {"Accept": "application/json"}
    if data is not None:
        headers["Content-Type"] = "application/json"
    if token:
        headers["Authorization"] = f"Bearer {token}"
    message = urllib.request.Request(
        url, data=json.dumps(data).encode() if data is not None else None, headers=headers
    )
    try:
        response = urllib.request.urlopen(message, timeout=10)
    except urllib.error.HTTPError as error:
        response = error
    with response:
        return response.status, response.read()


def wait_ready(url):
    deadline = time.monotonic() + 90
    while time.monotonic() < deadline:
        try:
            if request(url)[0] == 200:
                return
        except OSError:
            pass
        time.sleep(2)
    raise SystemExit(f"Сервис не готов: {url}")


def expect(response, expected):
    status, body = response
    if status != expected:
        raise SystemExit(f"Ожидался HTTP {expected}, получен {status}: {body.decode(errors='replace')}")
    return json.loads(body) if body else {}


def release_url(api, repo):
    return f"{api}/api/v2/integrations/github/repos/{repo}/latest-release"


def wiremock_requests(url):
    found = expect(request(f"{url}/__admin/requests/find", {
        "method": "GET",
        "urlPath": "/repos/cli/cli/releases/latest",
        "headers": {
            "Accept": {"equalTo": "application/vnd.github+json"},
            "User-Agent": {"equalTo": "FaultAnalyzer/1.0"},
            "X-GitHub-Api-Version": {"equalTo": "2026-03-10"},
            "Authorization": {"absent": True},
        },
    }), 200)
    return max((entry["loggedDate"] for entry in found["requests"]), default=0)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("mode", choices=("mock", "real"))
    parser.add_argument("--api", required=True)
    parser.add_argument("--wiremock", default="http://127.0.0.1:1680")
    parser.add_argument("--smoke", action="store_true", help="Проверить подключение к mock перед нагрузкой")
    args = parser.parse_args()
    if args.smoke and args.mode != "mock":
        parser.error("--smoke доступен только в режиме mock")
    wait_ready(f"{args.api}/api/health/ready")
    mock = args.mode == "mock"
    if mock:
        wait_ready(f"{args.wiremock}/__admin/mappings")
        previous = wiremock_requests(args.wiremock)

    url = release_url(args.api, "cli/cli")
    if not args.smoke:
        expect(request(url), 401)
        print("Без JWT: HTTP 401")
    login = expect(request(f"{args.api}/api/v2/users/login", {
        "username": "admin", "password": "AdminSecret123!",
    }), 200)
    release = expect(request(url, token=login["token"]), 200)

    tag = release["tagName"]
    published_at = datetime.fromisoformat(release["publishedAt"])
    if not tag or published_at.tzinfo is None or not release["htmlUrl"].startswith(
        "https://github.com/cli/cli/releases/tag/"
    ):
        raise SystemExit(f"Некорректный ответ о релизе: {release}")
    if mock:
        if (tag != "v0.0.0-lab8"
            or release["htmlUrl"] != "https://github.com/cli/cli/releases/tag/v0.0.0-lab8"
            or published_at != datetime.fromisoformat("2025-01-01T00:00:00+00:00")):
            raise SystemExit(f"Не совпал фиксированный ответ WireMock: {release}")
        if wiremock_requests(args.wiremock) <= previous:
            raise SystemExit("В журнале WireMock нет нового запроса с ожидаемыми заголовками.")
    if mock and not args.smoke:
        for repo, status in (
            ("invalid_owner/repo", 400),
            ("lab8/no-release", 404),
            ("lab8/unavailable", 502),
            ("lab8/malformed", 502),
            ("lab8/timeout", 504),
        ):
            problem = expect(request(release_url(args.api, repo), token=login["token"]), status)
            if problem.get("status") != status or not problem.get("title"):
                raise SystemExit(f"Некорректный ProblemDetails: {problem}")
            print(f"{repo}: HTTP {status}")
    print(f"{args.mode}: HTTP 200, {tag}, {release['publishedAt']}, {release['htmlUrl']}")


if __name__ == "__main__":
    main()
