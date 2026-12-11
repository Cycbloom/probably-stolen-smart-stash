"""Validate the game CSVs and the localization keys shipped by Smart Stash."""
import csv
import re
from pathlib import Path
from string import Formatter

project = Path(__file__).resolve().parents[1]
localization = project / "Localization"
expected = {"en", "zh", "de", "es", "fr", "it", "ja", "ko", "pl", "ptBR", "ru"}
if {path.stem for path in localization.glob("*.csv")} != expected:
    raise SystemExit("Unexpected Smart Stash locale set")


def load(locale):
    result = {}
    with (localization / f"{locale}.csv").open(encoding="utf-8", newline="") as stream:
        for key, text in csv.reader(stream, strict=True):
            if not re.fullmatch(r"[a-z][a-z0-9_]*", key) or key in result or not text.strip():
                raise ValueError(f"{locale}: invalid or duplicate translation: {key}")
            result[key] = text
    return result


def fields(template):
    return {name for _, name, _, _ in Formatter().parse(template) if name is not None}


baseline = load("en")
source_keys = set()
for source in (project / "src").glob("*.cs"):
    code = source.read_text(encoding="utf-8")
    source_keys.update(re.findall(r'Loc\.Get\("([a-z][a-z0-9_]*)"', code))
    source_keys.update(re.findall(r'"((?:reason_|category_|sample_|run_|restock_)[a-z0-9_]+)"', code))
if source_keys - baseline.keys():
    raise SystemExit(f"Missing English translations: {sorted(source_keys - baseline.keys())}")
for locale in sorted(expected - {"en"}):
    table = load(locale)
    if locale == "zh" and table.keys() != baseline.keys():
        raise SystemExit("Chinese and English must cover the same keys")
    for key, text in table.items():
        if key not in baseline or fields(text) != fields(baseline[key]):
            raise SystemExit(f"{locale}: unknown key or mismatched placeholders: {key}")
    print(f"{locale}: {len(table)}/{len(baseline)} strings")
