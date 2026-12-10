#!/bin/bash
set -e

SCENARIO=${1:-"scenarios/lab4/scenario_a_rampup.js"}
TAG=${2:-"rampup"}
ERROR_RATE=${3:-"0.0"}

TARGET_DIR="results/$TAG"
mkdir -p "$TARGET_DIR"

OUT_CSV="$TARGET_DIR/k6_raw.csv"
rm -f "$OUT_CSV" "$TARGET_DIR/resources_timeseries.csv" "$TARGET_DIR/resources_summary.json"

echo "=========================================================="
echo "Запуск сценария: $SCENARIO -> $TARGET_DIR (Процент ошибок: $ERROR_RATE)"
echo "=========================================================="

python scripts/resource_monitor.py --output-dir "$TARGET_DIR" &
MONITOR_PID=$!
sleep 1

taskset -c 12,13 k6 run \
    -e ERROR_RATE="$ERROR_RATE" \
    --out "csv=$OUT_CSV" \
    "$SCENARIO"

kill -SIGINT $MONITOR_PID 2>/dev/null || true
wait $MONITOR_PID 2>/dev/null || true

python scripts/plot_load_results.py --dir "$TARGET_DIR"