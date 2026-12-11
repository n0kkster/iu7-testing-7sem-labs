#!/usr/bin/env bash
set -euo pipefail

api_url="http://127.0.0.1:${LAB8_API_PORT:-1688}"
mock_url="http://127.0.0.1:${LAB8_WIREMOCK_PORT:-1680}"
prometheus_url="http://127.0.0.1:${LAB8_PROMETHEUS_PORT:-1690}"
grafana_url="http://127.0.0.1:${LAB8_GRAFANA_PORT:-3008}"
vus="${LAB8_VUS:-500}"
duration="${LAB8_DURATION:-10m}"

python3 scripts/lab8-e2e.py mock --smoke --api "$api_url" --wiremock "$mock_url"
curl --fail --silent --show-error --max-time 10 "$prometheus_url/-/ready" > /dev/null
curl --fail --silent --show-error --max-time 10 "$grafana_url/api/dashboards/uid/analyzer-lab8" > /dev/null

resource_query='sum(rate(dotnet_process_cpu_time_seconds_total{job="analyzer-api"}[30s])) and on() count(dotnet_process_memory_working_set_bytes{job="analyzer-api"})'
for attempt in {1..15}; do
    if curl --fail --silent --show-error --max-time 5 --get "$prometheus_url/api/v1/query" \
        --data-urlencode "query=$resource_query" | jq -e '.data.result | length > 0' > /dev/null; then
        break
    fi
    if (( attempt == 15 )); then
        echo "Prometheus не получает метрики CPU и памяти. Проверьте конфигурацию mock-стенда." >&2
        exit 1
    fi
    sleep 2
done

mkdir -p results/lab8
output=$(mktemp -d "$PWD/results/lab8/$(date -u +%Y%m%dT%H%M%SZ)-XXXXXX")
run_id=${output##*/}
context="$output/load_context.json"
trap 'rm -f -- "$context"' EXIT

API_URL="$api_url" LOAD_CONTEXT_PATH="$context" bash ./scripts/seed-load-data.sh
jq -e '(.users | length) == 10 and (.components | length) == 10' "$context" > /dev/null

start=$(date +%s)
k6_status=0
K6_PROMETHEUS_RW_SERVER_URL="$prometheus_url/api/v1/write" \
K6_PROMETHEUS_RW_TREND_STATS='p(95)' \
LAB4_CONTEXT="$context" LAB8_GITHUB_MOCK=1 LAB8_VUS="$vus" LAB8_DURATION="$duration" ERROR_RATE=0 \
    k6 run --quiet --no-color --tag "testid=$run_id" --out experimental-prometheus-rw \
    --summary-export "$output/k6-summary.json" scenarios/lab4/scenario_c_soak.js 2>&1 \
    | tee "$output/k6.log" || k6_status=$?
end=$(date +%s)
printf '{"run":"%s","start":%s,"end":%s,"vus":%s,"duration":"%s","k6ExitCode":%s}\n' \
    "$run_id" "$start" "$end" "$vus" "$duration" "$k6_status" > "$output/run.json"

echo "Артефакты: $output"
report_status=0
if [[ -s "$output/k6-summary.json" ]]; then
    python3 scripts/lab8-report.py "$output" --grafana "$grafana_url" || report_status=$?
else
    echo "Сводка k6 отсутствует. Проверьте $output/k6.log." >&2
    report_status=1
fi

if (( k6_status != 0 )); then
    exit "$k6_status"
fi
exit "$report_status"
