from __future__ import annotations

import argparse
import json
import os
from datetime import datetime
from pathlib import Path

from marineenvironment import MarineEnvironment
from marineenvironment.validation import compare_legacy_with_sdk, load_legacy_results


def _noneable(value: str | None) -> str | None:
    if value is None:
        return None
    text = value.strip()
    return None if text.lower() in {"", "none", "null", "-"} else text


def _parse_when(value: str) -> datetime:
    try:
        return datetime.fromisoformat(value)
    except ValueError as exc:
        raise argparse.ArgumentTypeError(
            "--when must be ISO-8601, for example 2026-09-17T12:00:00"
        ) from exc


def _fmt(value):
    if value is None:
        return "-"
    if isinstance(value, float):
        return f"{value:.6f}"
    return str(value)


def _print_summary(report: dict) -> None:
    print("\n=== MarineEnvironment legacy comparison ===")

    depth = report["average_depth"]
    print(
        "Average depth:",
        f'legacy={_fmt(depth["legacy"])} m, '
        f'dll={_fmt(depth["dll"])} m, '
        f'|diff|={_fmt(depth["absolute_difference"])} m',
    )

    current = report.get("average_current")
    if current and current.get("comparable"):
        print(
            "Average current U:",
            f'legacy={_fmt(current["eastward"]["legacy"])} m/s, '
            f'dll={_fmt(current["eastward"]["dll"])} m/s, '
            f'|diff|={_fmt(current["eastward"]["absolute_difference"])}',
        )
        print(
            "Average current V:",
            f'legacy={_fmt(current["northward"]["legacy"])} m/s, '
            f'dll={_fmt(current["northward"]["dll"])} m/s, '
            f'|diff|={_fmt(current["northward"]["absolute_difference"])}',
        )
        print(
            "Average current speed:",
            f'legacy={_fmt(current["speed"]["legacy"])} m/s, '
            f'dll={_fmt(current["speed"]["dll"])} m/s, '
            f'|diff|={_fmt(current["speed"]["absolute_difference"])}',
        )
        print(
            "Average current direction:",
            f'legacy={_fmt(current["direction"]["legacy"])} deg, '
            f'dll={_fmt(current["direction"]["dll"])} deg, '
            f'angular diff={_fmt(current["direction"]["absolute_difference_degrees"])} deg',
        )
    elif current:
        print("Average current: not comparable -", current.get("reason"))
    else:
        print("Average current: legacy or DLL value unavailable")

    ssp = report["ssp"]
    print(
        "SSP:",
        f'{ssp["matched_layer_count"]}/{ssp["legacy_layer_count"]} legacy layers matched, '
        f'max |diff|={_fmt(ssp["max_absolute_sound_speed_difference"])} m/s, '
        f'mean |diff|={_fmt(ssp["mean_absolute_sound_speed_difference"])} m/s',
    )

    grade = report.get("seabed_grade")
    if grade is not None:
        print(
            "Seabed grade:",
            f'{grade["matched_cells"]}/{grade["total_cells"]} matched '
            f'({grade["match_percent"]:.2f}%), '
            f'mismatches={grade["mismatch_count"]}',
        )
        if grade["mismatch_examples"]:
            print("First mismatches:")
            for item in grade["mismatch_examples"][:10]:
                print(
                    f'  [{item["row"]},{item["column"]}] '
                    f'({item["latitude"]:.5f}, {item["longitude"]:.5f}) '
                    f'legacy={item["legacy"]} dll={item["dll"]}'
                )
    else:
        print("Seabed grade: skipped")


def main() -> None:
    parser = argparse.ArgumentParser(
        description=(
            "Compare legacy Python GUI CSV outputs with MarineEnvironment.dll "
            "through the Python SDK 0.2+."
        )
    )
    parser.add_argument("legacy_dir", help="Folder containing avg_current.csv, avg_ssp.csv, seafloor_grade.csv")
    parser.add_argument(
        "--config",
        default=os.environ.get("MARINEENV_CONFIG", r".\config\marineenvironment.json"),
        help="marineenvironment.json path (default: ./config/marineenvironment.json or MARINEENV_CONFIG)",
    )
    parser.add_argument("--when", required=True, type=_parse_when, help="Analysis time, e.g. 2026-09-17T12:00:00")
    parser.add_argument("--bathymetry-source", default="BADA2024_BATHYMETRY")
    parser.add_argument("--current-source", default="KHOA_DAILY_CURRENT")
    parser.add_argument("--temperature-source", default="KODC_CT_9423")
    parser.add_argument("--salinity-source", default="KODC_SA_9423")
    parser.add_argument("--terrain-source", default="VGG_ROUGHNESS")
    parser.add_argument("--contact-density", type=int, choices=(1, 2, 3), default=1)
    parser.add_argument("--fallback-terrain", choices=("Flat", "Normal", "Rough"), default="Flat")
    parser.add_argument("--ssp-depth-tolerance", type=float, default=0.1)
    parser.add_argument("--skip-grade", action="store_true")
    parser.add_argument(
        "--report",
        default=None,
        help="JSON report path (default: <legacy_dir>/dll_comparison_report.json)",
    )

    args = parser.parse_args()
    legacy_dir = Path(args.legacy_dir).expanduser().resolve()
    report_path = (
        Path(args.report).expanduser().resolve()
        if args.report
        else legacy_dir / "dll_comparison_report.json"
    )

    legacy = load_legacy_results(legacy_dir)

    with MarineEnvironment() as env:
        init = env.initialize(Path(args.config).expanduser().resolve())
        if not init.get("success", False):
            print("WARNING: initialization reported success=False; source states will be checked individually.")

        report = compare_legacy_with_sdk(
            env,
            legacy,
            when=args.when,
            bathymetry_source_id=_noneable(args.bathymetry_source),
            current_source_id=_noneable(args.current_source),
            temperature_source_id=_noneable(args.temperature_source),
            salinity_source_id=_noneable(args.salinity_source),
            terrain_source_id=_noneable(args.terrain_source),
            contact_density=args.contact_density,
            fallback_terrain=args.fallback_terrain,
            ssp_depth_tolerance_meters=args.ssp_depth_tolerance,
            compare_grade=not args.skip_grade,
        )

    report_path.parent.mkdir(parents=True, exist_ok=True)
    report_path.write_text(
        json.dumps(report, ensure_ascii=False, indent=2, default=str),
        encoding="utf-8",
    )

    _print_summary(report)
    print("\nReport:", report_path)
    print("\nNOTE:")
    for note in report["notes"]:
        print(" -", note)


if __name__ == "__main__":
    main()
