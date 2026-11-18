#!/usr/bin/env python3
import subprocess
import time
import json
import csv
import signal
import sys
import os
import re
import argparse
import numpy as np

CONTAINERS = [
    "analyzer-stand-api",
    "analyzer-stand-postgres",
    "analyzer-stand-neo4j"
]

data_records = []
running = True

def signal_handler(sig, frame):
    global running
    running = False

signal.signal(signal.SIGINT, signal_handler)
signal.signal(signal.SIGTERM, signal_handler)

UNIT_MULTIPLIERS = {
    "b": 1e-6, "k": 1e-3, "kb": 1e-3, "kib": 0.001024,
    "m": 1.0, "mb": 1.0, "mib": 1.048576,
    "g": 1000.0, "gb": 1000.0, "gib": 1073.741824,
}

def parse_bytes(val_str):
    val_str = val_str.strip()
    if not val_str or val_str == "--":
        return 0.0
    match = re.match(r"^([0-9.]+)\s*([a-zA-Z]+)?", val_str)
    if not match:
        return 0.0
    num = float(match.group(1))
    unit = (match.group(2) or "b").lower()
    return num * UNIT_MULTIPLIERS.get(unit, 1.0)

def collect_metrics():
    cmd = [
        "docker", "stats", "--no-stream",
        "--format", "{{.Name}},{{.CPUPerc}},{{.MemUsage}},{{.BlockIO}}"
    ] + CONTAINERS
    try:
        output = subprocess.check_output(cmd, text=True, stderr=subprocess.DEVNULL)
    except Exception:
        return

    timestamp = time.time()
    for line in output.strip().splitlines():
        parts = line.split(",")
        if len(parts) < 4:
            continue
        c_name, cpu_str, mem_str, block_str = [p.strip() for p in parts]
        
        cpu_val = float(cpu_str.replace("%", "").strip() or 0.0)
        mem_used = parse_bytes(mem_str.split("/")[0])
        
        block_parts = block_str.split("/")
        block_read = parse_bytes(block_parts[0]) if len(block_parts) > 0 else 0.0
        block_write = parse_bytes(block_parts[1]) if len(block_parts) > 1 else 0.0

        data_records.append({
            "timestamp": timestamp,
            "container": c_name,
            "cpu_percent": cpu_val,
            "ram_mb": mem_used,
            "block_read_mb": block_read,
            "block_write_mb": block_write
        })

def save_results(output_dir):
    os.makedirs(output_dir, exist_ok=True)
    timeseries_file = os.path.join(output_dir, "resources_timeseries.csv")
    summary_file = os.path.join(output_dir, "resources_summary.json")

    if data_records:
        with open(timeseries_file, "w", newline="") as f:
            writer = csv.DictWriter(f, fieldnames=data_records[0].keys())
            writer.writeheader()
            writer.writerows(data_records)

    summary = {}
    for c_name in CONTAINERS:
        c_data = [r for r in data_records if r["container"] == c_name]
        if not c_data:
            continue

        cpu_vals = [r["cpu_percent"] for r in c_data]
        ram_vals = [r["ram_mb"] for r in c_data]
        read_vals = [r["block_read_mb"] for r in c_data]
        write_vals = [r["block_write_mb"] for r in c_data]

        summary[c_name] = {
            "cpu_percent": {
                "min": round(float(np.min(cpu_vals)), 2),
                "max": round(float(np.max(cpu_vals)), 2),
                "median": round(float(np.median(cpu_vals)), 2),
                "mean": round(float(np.mean(cpu_vals)), 2)
            },
            "ram_mb": {
                "min": round(float(np.min(ram_vals)), 2),
                "max": round(float(np.max(ram_vals)), 2),
                "median": round(float(np.median(ram_vals)), 2),
                "mean": round(float(np.mean(ram_vals)), 2)
            },
            "disk_io_mb": {
                "read_delta_mb": round(float(read_vals[-1] - read_vals[0]), 2) if len(read_vals) > 1 else 0.0,
                "write_delta_mb": round(float(write_vals[-1] - write_vals[0]), 2) if len(write_vals) > 1 else 0.0
            }
        }

    with open(summary_file, "w") as f:
        json.dump(summary, f, indent=2)

    print(f"Метрики ресурсов сохранены в {summary_file}")

def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--output-dir", default="results", help="Папка для сохранения")
    args = parser.parse_args()

    print(f"Старт мониторинга контейнеров (Вывод в: {args.output_dir})")
    while running:
        collect_metrics()
        time.sleep(1.0)
    save_results(args.output_dir)

if __name__ == "__main__":
    main()