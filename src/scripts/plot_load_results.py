#!/usr/bin/env python3
import os
import json
import argparse
import pandas as pd
import numpy as np
import matplotlib.pyplot as plt

def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--dir", required=True, help="Папка с результатами сценария")
    args = parser.parse_args()

    k6_file = os.path.join(args.dir, "k6_raw.csv")
    res_file = os.path.join(args.dir, "resources_timeseries.csv")
    summary_file = os.path.join(args.dir, "resources_summary.json")
    plots_dir = os.path.join(args.dir, "plots")
    os.makedirs(plots_dir, exist_ok=True)

    if not os.path.exists(k6_file):
        print(f"Файл {k6_file} не найден!")
        return

    print(f"Обработка данных из {args.dir}...")

    # 1. Чтение метрик k6 (только длительность запросов http_req_duration)
    df_k6 = pd.read_csv(k6_file)
    df_lat = df_k6[df_k6['metric_name'] == 'http_req_duration'].copy()
    
    if df_lat.empty:
        print("Нет записей http_req_duration в k6_raw.csv")
        return

    # Относительное время теста в секундах
    t0 = df_lat['timestamp'].min()
    df_lat['rel_time_s'] = df_lat['timestamp'] - t0
    lat_ms = df_lat['metric_value'].values

    # 2. Расчет перцентилей задержки 
    p50, p75, p90, p95, p99 = np.percentile(lat_ms, [50, 75, 90, 95, 99])

    # 3. Расчет RPS
    df_lat['sec_bin'] = df_lat['rel_time_s'].astype(int)
    rps_series = df_lat.groupby('sec_bin')['metric_value'].count()
    rps_min = rps_series.min() if not rps_series.empty else 0
    rps_max = rps_series.max() if not rps_series.empty else 0
    rps_mean = rps_series.mean() if not rps_series.empty else 0
    rps_median = rps_series.median() if not rps_series.empty else 0

    # =========================================================================
    # ГРАФИК 1: Задержка во времени
    # =========================================================================
    plt.figure(figsize=(10, 5))
    plt.scatter(df_lat['rel_time_s'], df_lat['metric_value'], alpha=0.3, s=8, color="#1f77b4")
    plt.axhline(p50, color='green', linestyle='--', label=f'p50: {p50:.1f} ms')
    plt.axhline(p95, color='orange', linestyle='--', label=f'p95: {p95:.1f} ms')
    plt.axhline(p99, color='red', linestyle='--', label=f'p99: {p99:.1f} ms')
    plt.title(f"Задержка ответа во времени ({os.path.basename(args.dir)})", fontweight='bold')
    plt.xlabel("Время теста (сек)")
    plt.ylabel("Задержка (мс)")
    plt.grid(True, linestyle='--', alpha=0.5)
    plt.legend()
    plt.tight_layout()
    plt.savefig(os.path.join(plots_dir, "01_latency_time_series.png"), dpi=200)
    plt.close()

    # =========================================================================
    # ГРАФИК 2: Кривая распределения по перцентилям
    # =========================================================================
    ranks = np.linspace(0, 99.9, 500)
    pct_vals = np.percentile(lat_ms, ranks)

    plt.figure(figsize=(8, 5))
    plt.plot(ranks, pct_vals, color="#2ca02c", linewidth=2)
    for p, val in zip([50, 75, 90, 95, 99], [p50, p75, p90, p95, p99]):
        plt.scatter([p], [val], color="red", s=30, zorder=5)
        plt.annotate(f"p{p}: {val:.1f}ms", (p, val), textcoords="offset points", xytext=(-15, 10), fontsize=9)
    plt.xticks([50, 75, 90, 95, 99])
    plt.title("Распределение задержек по перцентилям", fontweight='bold')
    plt.xlabel("Перцентиль (%)")
    plt.ylabel("Задержка (мс)")
    plt.grid(True, linestyle='--', alpha=0.5)
    plt.tight_layout()
    plt.savefig(os.path.join(plots_dir, "02_percentiles_curve.png"), dpi=200)
    plt.close()

    # =========================================================================
    # ГРАФИК 3: Гистограмма распределения 
    # =========================================================================
    limit = np.percentile(lat_ms, 99.5)
    plt.figure(figsize=(8, 5))
    plt.hist(lat_ms[lat_ms <= limit], bins=40, color="#3b528b", alpha=0.7, edgecolor='black', density=True)
    plt.title("Гистограмма плотности распределения задержек", fontweight='bold')
    plt.xlabel("Задержка (мс)")
    plt.ylabel("Плотность")
    plt.grid(True, linestyle='--', alpha=0.5)
    plt.tight_layout()
    plt.savefig(os.path.join(plots_dir, "03_latency_histogram.png"), dpi=200)
    plt.close()

    # =========================================================================
    # ГРАФИК 4: Ресурсы
    # =========================================================================
    fig, (ax_rps, ax_cpu, ax_ram) = plt.subplots(3, 1, figsize=(11, 10), sharex=True)

    # 1. Панель RPS
    ax_rps.plot(rps_series.index, rps_series.values, color="#d62728", linewidth=1.8)
    ax_rps.set_title("Пропускная способность (RPS) во времени", fontweight='bold')
    ax_rps.set_ylabel("RPS")
    ax_rps.grid(True, linestyle='--', alpha=0.5)

    # 2. Панели CPU и RAM
    if os.path.exists(res_file):
        df_res = pd.read_csv(res_file)
        t0_res = df_res['timestamp'].min()
        df_res['rel_time_s'] = df_res['timestamp'] - t0_res

        colors = {
            "stand-api": "#1f77b4",
            "stand-postgres": "#ff7f0e",
            "stand-neo4j": "#2ca02c"
        }

        for c_name in df_res['container'].unique():
            c_df = df_res[df_res['container'] == c_name]
            short_name = c_name.replace("analyzer-stand-", "")
            c_color = colors.get(short_name, None)

            # CPU%
            ax_cpu.plot(c_df['rel_time_s'], c_df['cpu_percent'], label=f"{short_name} CPU%", linewidth=1.5, color=c_color)
            
            # RAM (МБ)
            ax_ram.plot(c_df['rel_time_s'], c_df['ram_mb'], label=f"{short_name} RAM", linewidth=1.5, color=c_color)

        ax_cpu.set_title("Утилизация CPU контейнерами стенда", fontweight='bold')
        ax_cpu.set_ylabel("CPU %")
        ax_cpu.grid(True, linestyle='--', alpha=0.5)
        ax_cpu.legend(loc='upper right')

        ax_ram.set_title("Потребление памяти (RAM) контейнерами стенда", fontweight='bold')
        ax_ram.set_xlabel("Время теста (сек)")
        ax_ram.set_ylabel("RAM (МБ)")
        ax_ram.grid(True, linestyle='--', alpha=0.5)
        ax_ram.legend(loc='upper right')

    plt.tight_layout()
    plt.savefig(os.path.join(plots_dir, "04_rps_and_resources.png"), dpi=200)
    plt.close()

    # Вывод сводного отчета в консоль
    print("\n" + "="*80)
    print(f"  ИТОГОВЫЙ ОТЧЕТ: {os.path.basename(args.dir).upper()}")
    print("="*80)
    print(f"Всего запросов:         {len(lat_ms)}")
    print(f"Задержка p50 (медиана): {p50:.2f} ms")
    print(f"Задержка p75:           {p75:.2f} ms")
    print(f"Задержка p90:           {p90:.2f} ms")
    print(f"Задержка p95:           {p95:.2f} ms")
    print(f"Задержка p99:           {p99:.2f} ms")
    print(f"Min / Max / Mean:       {lat_ms.min():.2f} / {lat_ms.max():.2f} / {lat_ms.mean():.2f} ms")
    print("-"*80)
    print(f"Пропускная способность (RPS):")
    print(f"Min: {rps_min} | Max: {rps_max} | Mean: {rps_mean:.1f} | Median: {rps_median:.1f}")
    
    # Печать статистики по ресурсам (Требование 8)
    if os.path.exists(summary_file):
        print("-"*80)
        print(f"{'Компонент':<24} | {'CPU p50':<8} | {'CPU Max':<8} | {'RAM p50 (MB)':<12} | {'RAM Max (MB)':<12}")
        print("-"*80)
        with open(summary_file, "r") as f:
            summary_data = json.load(f)
            for comp, stats in summary_data.items():
                short = comp.replace("analyzer-stand-", "")
                cpu_med = f"{stats['cpu_percent']['median']}%"
                cpu_max = f"{stats['cpu_percent']['max']}%"
                ram_med = f"{stats['ram_mb']['median']} MB"
                ram_max = f"{stats['ram_mb']['max']} MB"
                print(f"{short:<24} | {cpu_med:<8} | {cpu_max:<8} | {ram_med:<12} | {ram_max:<12}")
    
    print("="*80)
    print(f"Графики построены {plots_dir}/\n")

if __name__ == "__main__":
    main()