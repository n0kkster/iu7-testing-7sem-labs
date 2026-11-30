import csv
import json
import re
import sys
from pathlib import Path
from urllib.parse import unquote, urlsplit

CA1502_MESSAGE = re.compile(r"^'(.+)' has a cyclomatic complexity of '(\d+)'\.")
TOP_COUNT = 20


def read_method_scores(diagnostics, source_root):
    for report in sorted(diagnostics.glob("*.sarif")):
        for run in json.loads(report.read_text(encoding="utf-8-sig"))["runs"]:
            for result in run.get("results", []):
                if result["ruleId"] != "CA1502":
                    continue

                message = result["message"]["text"]
                match = CA1502_MESSAGE.match(message)
                if match is None:
                    raise ValueError(f"Unrecognized CA1502 message: {message}")

                location = result["locations"][0]["physicalLocation"]
                uri = location["artifactLocation"]["uri"]
                file = (source_root / unquote(urlsplit(uri).path)).relative_to(source_root)
                method, score = match.groups()
                yield int(score), report.stem, file.as_posix(), location["region"]["startLine"], method


def render_report(methods, halstead, limit):
    above_limit = sum(score > limit for score, *_ in methods)
    lines = [
        "# Метрики C#",
        "",
        f"Количество измеренных методов — **{len(methods)}**. Максимальная сложность — **{methods[0][0]}** "
        f"при пороге **{limit}**. Число превышений — **{above_limit}**.",
        "",
        f"## Топ-{TOP_COUNT} методов по цикломатической сложности",
        "",
        "Цикломатическая сложность измеряет число независимых путей выполнения метода. "
        "Значения рассчитаны тем же анализатором CA1502, который проверяет порог при сборке.",
        "",
        "| Сложность | Метод | Файл и строка |",
        "| ---: | --- | --- |",
    ]
    lines.extend(
        f"| {score} | `{method}` | `{file}:{line}` |"
        for score, _, file, line, method in methods[:TOP_COUNT]
    )
    lines.extend([
        "",
        f"## Топ-{TOP_COUNT} файлов по объёму Холстеда",
        "",
        "Объём учитывает количество и разнообразие операторов и операндов. "
        "Трудность учитывает разнообразие операторов и частоту повторения операндов. "
        "Трудоёмкость равна произведению объёма на трудность.",
        "",
        "| Файл | Объём | Трудность | Трудоёмкость |",
        "| --- | ---: | ---: | ---: |",
    ])
    lines.extend(
        f"| `{row['File']}` | {row['Volume']} | {row['Difficulty']} | {row['Effort']} |"
        for row in halstead[:TOP_COUNT]
    )
    lines.extend([
        "",
        "Полные таблицы `cyclomatic.tsv` и `halstead.tsv` доступны в артефакте `lab7-metrics`.",
        "",
    ])
    return "\n".join(lines)


def main(diagnostics, output):
    source_root = Path(__file__).resolve().parent.parent
    limit = int((source_root / "CodeMetricsConfig.txt").read_text().split(":", 1)[1])
    methods = sorted(read_method_scores(diagnostics, source_root), key=lambda row: (-row[0], *row[1:]))
    with (output / "halstead.tsv").open(encoding="utf-8", newline="") as stream:
        halstead = sorted(csv.DictReader(stream, delimiter="\t"), key=lambda row: (-float(row["Volume"]), row["File"]))
    if not methods or not halstead:
        raise ValueError("Both method scores and Halstead metrics are required to generate the report.")

    with (output / "cyclomatic.tsv").open("w", encoding="utf-8", newline="") as stream:
        writer = csv.writer(stream, delimiter="\t", lineterminator="\n")
        writer.writerow(["Complexity", "Project", "File", "Line", "Method"])
        writer.writerows(methods)
    (output / "report.md").write_text(render_report(methods, halstead, limit), encoding="utf-8")


if __name__ == "__main__":
    main(*(Path(argument) for argument in sys.argv[1:]))
