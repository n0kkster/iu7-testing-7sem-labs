#!/usr/bin/env python3
import argparse
import json
import math
import urllib.request
from datetime import datetime, timezone
from pathlib import Path
from urllib.parse import urlencode


def fetch_json(url, payload=None):
    headers = {"Content-Type": "application/json"} if payload is not None else {}
    data = json.dumps(payload).encode() if payload is not None else None
    with urllib.request.urlopen(urllib.request.Request(url, data, headers), timeout=15) as response:
        return json.load(response)


def read_dashboard(grafana, run, start, end):
    dashboard = fetch_json(f"{grafana}/api/dashboards/uid/analyzer-lab8")["dashboard"]
    queries = []
    for panel in dashboard["panels"]:
        for target in panel["targets"]:
            queries.append({
                "refId": f'{panel["id"]}{target["refId"]}',
                "datasource": panel["datasource"],
                "expr": target["expr"].replace("$run", run),
                "range": True,
                "intervalMs": 5000,
                "maxDataPoints": 250,
            })
    payload = {"from": str(start), "to": str(end), "queries": queries}
    results = fetch_json(f"{grafana}/api/ds/query", payload)["results"]
    return payload, results


def check_dashboard(payload, results, requested_vus):
    peaks = {}
    for query in payload["queries"]:
        ref = query["refId"]
        result = results[ref]
        points = [
            (timestamp, value)
            for frame in result.get("frames", [])
            for timestamp, value in zip(*frame["data"]["values"])
            if isinstance(value, (int, float)) and math.isfinite(value)
        ]
        if result["status"] != 200 or not points:
            raise SystemExit(f"Grafana не вернула метрики для {query['expr']}.")
        peaks[ref] = max(value for _, value in points)
        if ref in ("6A", "7A"):
            first = min(timestamp for timestamp, _ in points)
            last = max(timestamp for timestamp, _ in points)
            if first > int(payload["from"]) + 15_000 or last < int(payload["to"]) - 15_000:
                raise SystemExit(f"Метрики ресурсов {query['expr']} покрывают только часть прогона.")
    if peaks["1A"] != requested_vus:
        raise SystemExit(f"Grafana показывает {peaks['1A']:g} VU, ожидается {requested_vus}.")
    return peaks


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("directory", type=Path)
    parser.add_argument("--grafana", default="http://127.0.0.1:3008")
    args = parser.parse_args()
    root = args.directory
    run = json.loads((root / "run.json").read_text())
    metrics = json.loads((root / "k6-summary.json").read_text())["metrics"]
    start, end = run["start"] * 1000, run["end"] * 1000
    payload, results = read_dashboard(args.grafana, run["run"], start, end)
    (root / "grafana-series.json").write_text(json.dumps({"query": payload, "results": results}, indent=2) + "\n")
    peaks = check_dashboard(payload, results, run["vus"])

    total = metrics["http_reqs"]
    failed = metrics["http_req_failed"]["value"]
    duration = metrics["http_req_duration"]
    release = metrics["http_reqs{name:GET /integrations/github/latest-release}"]
    release_valid = metrics["github_release_valid"]["value"]
    release_duration = metrics["github_release_duration"]
    params = urlencode({"var-run": run["run"], "from": start, "to": end})
    dashboard = f"{args.grafana}/d/analyzer-lab8?{params}"
    started = datetime.fromtimestamp(run["start"], tz=timezone.utc).isoformat()
    finished = datetime.fromtimestamp(run["end"], tz=timezone.utc).isoformat()
    report = f"""# ЛР 8. Нагрузочный прогон {run['run']}

Сценарий ЛР 4 с WireMock, {run['vus']} VU, {run['duration']}, ERROR_RATE=0.
Начало {started}, завершение вместе с graceful stop {finished}.
Код завершения k6 — {run['k6ExitCode']}.

| Запросы | Количество | Запросов/с | p95, мс | Неуспешные |
|---|---:|---:|---:|---:|
| Все | {total['count']:.0f} | {total['rate']:.2f} | {duration['p(95)']:.2f} | {failed:.2%} |
| Релиз | {release['count']:.0f} | {release['rate']:.2f} | {release_duration['p(95)']:.2f} | {1 - release_valid:.2%} |

Для запроса релиза проверены HTTP 200 и тег WireMock.
Grafana вернула данные для всех серий, включая максимум {run['vus']} VU.
Пиковая загрузка процесса API за 30-секундные окна составила {peaks['6A'] / 100:.2f} логического CPU.
Максимальный рабочий набор процесса API — {peaks['7A'] / 1024**2:.2f} МиБ.

[Дашборд Grafana]({dashboard}) · [Сводка k6](k6-summary.json) · [Ряды Grafana](grafana-series.json)
"""
    (root / "report.md").write_text(report)
    print(report)


if __name__ == "__main__":
    main()
