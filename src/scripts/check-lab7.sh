#!/usr/bin/env bash
set -euo pipefail

cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.."

if [[ $# -gt 1 ]]; then
    echo "Usage: $0 [report-directory]" >&2
    exit 2
fi

if [[ $# -eq 1 ]]; then
    mkdir -p -- "$1"
    report_dir=$(cd -- "$1" && pwd)
    diagnostics=$(mktemp -d)
    trap 'rm -rf -- "$diagnostics"' EXIT

    DOTNET_NOLOGO=1 dotnet run --project scripts/Halstead/Halstead.csproj -- Analyzer.slnx > "$report_dir/halstead.tsv"
    printf 'CA1502: 0\n' > "$diagnostics/CodeMetricsConfig.txt"
    echo "Collecting cyclomatic complexity for the report"
    dotnet build Analyzer.slnx -c Release -m:1 --nologo -clp:ErrorsOnly \
        -p:PreferredUILang=en-US -p:Lab7MetricsReportDirectory="$diagnostics"
    python3 scripts/report-lab7.py "$diagnostics" "$report_dir"
else
    echo "Halstead metrics (TSV)"
    dotnet run --project scripts/Halstead/Halstead.csproj -- Analyzer.slnx
fi

echo "Checking C# style, types and cyclomatic complexity (maximum 10)"
dotnet build Analyzer.slnx -c Release -p:Lab7Analysis=true -m:1 --nologo
