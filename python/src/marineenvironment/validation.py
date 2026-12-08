from __future__ import annotations

import csv
import math
from dataclasses import dataclass
from pathlib import Path
from typing import Any, Iterable


@dataclass(frozen=True)
class LegacyGrid:
    longitudes: list[float]
    latitudes: list[float]
    grades: list[list[str]]

    @property
    def columns(self) -> int:
        return len(self.longitudes)

    @property
    def rows(self) -> int:
        return len(self.latitudes)

    @property
    def area_bounds(self) -> dict[str, float]:
        """Bounds whose inclusive endpoints match the saved legacy cell centers."""
        return {
            "min_latitude": min(self.latitudes),
            "max_latitude": max(self.latitudes),
            "min_longitude": min(self.longitudes),
            "max_longitude": max(self.longitudes),
        }

    @property
    def grade_bounds(self) -> dict[str, float]:
        """Reconstruct the original ROI edges from the saved cell-center coordinates."""
        if self.columns < 2 or self.rows < 2:
            raise ValueError(
                "At least a 2x2 legacy grid is required to reconstruct seabed-grade cell edges."
            )

        lon_step = abs(self.longitudes[1] - self.longitudes[0])
        lat_step = abs(self.latitudes[1] - self.latitudes[0])
        return {
            "min_latitude": min(self.latitudes) - (lat_step / 2.0),
            "max_latitude": max(self.latitudes) + (lat_step / 2.0),
            "min_longitude": min(self.longitudes) - (lon_step / 2.0),
            "max_longitude": max(self.longitudes) + (lon_step / 2.0),
        }


@dataclass(frozen=True)
class LegacyResults:
    average_depth_meters: float | None
    current_eastward: float | None
    current_northward: float | None
    ssp: list[tuple[float, float]]
    grid: LegacyGrid

    @property
    def current_speed(self) -> float | None:
        if self.current_eastward is None or self.current_northward is None:
            return None
        return math.hypot(self.current_eastward, self.current_northward)

    @property
    def current_direction(self) -> float | None:
        if self.current_eastward is None or self.current_northward is None:
            return None
        return (
            90.0
            - math.degrees(math.atan2(self.current_northward, self.current_eastward))
        ) % 360.0


def _finite_or_none(text: str) -> float | None:
    value = float(text)
    return value if math.isfinite(value) else None


def _normalize_grade(value: Any) -> str:
    if value is None:
        return "Land"
    text = str(value).strip()
    if text in ("", "--", "None", "null", "NaN"):
        return "Land"
    return text


def load_legacy_results(directory: str | Path) -> LegacyResults:
    """Load the three CSV files written by the legacy Python GUI."""
    root = Path(directory).expanduser().resolve()

    ssp_path = root / "avg_ssp.csv"
    current_path = root / "avg_current.csv"
    grade_path = root / "seafloor_grade.csv"

    missing = [str(path) for path in (ssp_path, grade_path) if not path.is_file()]
    if missing:
        raise FileNotFoundError("Legacy result file(s) not found:\n  " + "\n  ".join(missing))

    average_depth: float | None = None
    ssp: list[tuple[float, float]] = []
    with ssp_path.open("r", encoding="utf-8-sig", newline="") as handle:
        first = handle.readline().strip()
        if not first.startswith("# avg_depth_m,"):
            raise ValueError(f"Unexpected avg_ssp.csv first line: {first!r}")
        average_depth = _finite_or_none(first.split(",", 1)[1])

        reader = csv.reader(handle)
        header = next(reader, None)
        if header != ["depth_m", "sound_speed_m_per_s"]:
            raise ValueError(f"Unexpected avg_ssp.csv header: {header!r}")
        for row in reader:
            if not row:
                continue
            if len(row) < 2:
                raise ValueError(f"Invalid avg_ssp.csv row: {row!r}")
            depth = float(row[0])
            speed = float(row[1])
            if math.isfinite(depth) and math.isfinite(speed):
                ssp.append((depth, speed))

    eastward: float | None = None
    northward: float | None = None
    if current_path.is_file():
        with current_path.open("r", encoding="utf-8-sig", newline="") as handle:
            reader = csv.reader(handle)
            header = next(reader, None)
            if header != ["u_mean", "v_mean"]:
                raise ValueError(f"Unexpected avg_current.csv header: {header!r}")
            row = next(reader, None)
            if row is None or len(row) < 2:
                raise ValueError("avg_current.csv does not contain the mean vector row.")
            eastward = _finite_or_none(row[0])
            northward = _finite_or_none(row[1])

    with grade_path.open("r", encoding="utf-8-sig", newline="") as handle:
        rows = list(csv.reader(handle))

    if len(rows) < 4:
        raise ValueError("seafloor_grade.csv is incomplete.")
    if rows[0][:6] != ["lon_min", "lon_max", "lat_min", "lat_max", "nx", "ny"]:
        raise ValueError(f"Unexpected seafloor_grade.csv header: {rows[0]!r}")

    if len(rows[1]) < 6:
        raise ValueError("seafloor_grade.csv metadata row is incomplete.")
    nx = int(rows[1][4])
    ny = int(rows[1][5])
    longitudes = [float(value) for value in rows[2]]
    latitudes = [float(value) for value in rows[3]]

    if len(longitudes) != nx:
        raise ValueError(f"Legacy longitude count {len(longitudes)} != nx {nx}.")
    if len(latitudes) != ny:
        raise ValueError(f"Legacy latitude count {len(latitudes)} != ny {ny}.")
    if len(rows) < 4 + ny:
        raise ValueError(f"Legacy grade matrix has {len(rows) - 4} row(s), expected {ny}.")

    grades = []
    for index in range(ny):
        row = rows[4 + index]
        if len(row) != nx:
            raise ValueError(f"Legacy grade row {index} has {len(row)} cells, expected {nx}.")
        grades.append([_normalize_grade(value) for value in row])

    # DLL row 0 is north and column 0 is west. Normalize legacy orientation to match.
    if latitudes[0] < latitudes[-1]:
        latitudes.reverse()
        grades.reverse()
    if longitudes[0] > longitudes[-1]:
        longitudes.reverse()
        grades = [list(reversed(row)) for row in grades]

    return LegacyResults(
        average_depth_meters=average_depth,
        current_eastward=eastward,
        current_northward=northward,
        ssp=ssp,
        grid=LegacyGrid(longitudes=longitudes, latitudes=latitudes, grades=grades),
    )


def _angle_difference(a: float, b: float) -> float:
    return abs((a - b + 180.0) % 360.0 - 180.0)


def _number_difference(legacy: float | None, dll: float | None) -> dict[str, Any]:
    if legacy is None or dll is None:
        return {
            "legacy": legacy,
            "dll": dll,
            "absolute_difference": None,
            "comparable": False,
        }
    return {
        "legacy": legacy,
        "dll": dll,
        "absolute_difference": abs(dll - legacy),
        "comparable": True,
    }


def _compare_ssp(
    legacy: Iterable[tuple[float, float]],
    dll_profile: list[dict[str, Any]],
    depth_tolerance_meters: float,
) -> dict[str, Any]:
    legacy_points = list(legacy)
    dll_points = [
        (
            float(item["depth_meters"]),
            float(item["sound_speed_meters_per_second"]),
        )
        for item in dll_profile
    ]

    matches: list[dict[str, float]] = []
    missing_legacy_depths: list[float] = []
    used_dll: set[int] = set()

    for legacy_depth, legacy_speed in legacy_points:
        best_index = None
        best_distance = math.inf
        for index, (dll_depth, _) in enumerate(dll_points):
            distance = abs(dll_depth - legacy_depth)
            if distance < best_distance:
                best_index = index
                best_distance = distance

        if best_index is None or best_distance > depth_tolerance_meters:
            missing_legacy_depths.append(legacy_depth)
            continue

        dll_depth, dll_speed = dll_points[best_index]
        used_dll.add(best_index)
        matches.append(
            {
                "legacy_depth_meters": legacy_depth,
                "dll_depth_meters": dll_depth,
                "legacy_sound_speed": legacy_speed,
                "dll_sound_speed": dll_speed,
                "absolute_difference": abs(dll_speed - legacy_speed),
            }
        )

    differences = [item["absolute_difference"] for item in matches]
    return {
        "legacy_layer_count": len(legacy_points),
        "dll_layer_count": len(dll_points),
        "matched_layer_count": len(matches),
        "missing_legacy_depths": missing_legacy_depths,
        "dll_only_depths": [
            depth for i, (depth, _) in enumerate(dll_points) if i not in used_dll
        ],
        "max_absolute_sound_speed_difference": max(differences) if differences else None,
        "mean_absolute_sound_speed_difference": (
            sum(differences) / len(differences) if differences else None
        ),
        "matches": matches,
    }


def compare_legacy_with_sdk(
    env: Any,
    legacy: LegacyResults,
    *,
    when: Any,
    bathymetry_source_id: str | None = None,
    current_source_id: str | None = None,
    temperature_source_id: str | None = None,
    salinity_source_id: str | None = None,
    terrain_source_id: str | None = None,
    contact_density: int = 1,
    fallback_terrain: str = "Flat",
    ssp_depth_tolerance_meters: float = 0.1,
    compare_grade: bool = True,
) -> dict[str, Any]:
    """Compare legacy CSV outputs with the current DLL through the Python SDK."""
    grid = legacy.grid
    if grid.columns < 2 or grid.rows < 2:
        raise ValueError("Legacy comparison requires at least a 2x2 grid.")

    sources = {item["id"]: item for item in env.get_sources()}

    requested_sources = {
        "bathymetry": bathymetry_source_id,
        "current": current_source_id,
        "temperature": temperature_source_id,
        "salinity": salinity_source_id,
        "terrain": terrain_source_id if compare_grade else None,
    }
    source_status = {}
    for role, source_id in requested_sources.items():
        if source_id is None:
            source_status[role] = None
            continue
        state = sources.get(source_id)
        source_status[role] = state
        if state is None:
            raise ValueError(f"Configured source id was not found: {source_id} ({role})")
        if state["status"] != "Ready":
            raise RuntimeError(
                f"Source '{source_id}' ({role}) is not READY: "
                f"{state['status']} - {state.get('message')}"
            )

    area_kwargs: dict[str, Any] = {
        **grid.area_bounds,
        "width": grid.columns,
        "height": grid.rows,
        "when": when,
        "bathymetry_source_id": bathymetry_source_id,
        "current_source_id": current_source_id,
    }
    if temperature_source_id is not None or salinity_source_id is not None:
        if temperature_source_id is None or salinity_source_id is None:
            raise ValueError(
                "temperature_source_id and salinity_source_id must be supplied together."
            )
        area_kwargs["temperature_source_id"] = temperature_source_id
        area_kwargs["salinity_source_id"] = salinity_source_id

    # Remove None source ids so the wrapper does not send them.
    area_kwargs = {key: value for key, value in area_kwargs.items() if value is not None}
    area = env.analyze_area(**area_kwargs)

    current_report = None
    dll_current = area.get("database_average_current")
    if legacy.current_eastward is not None and legacy.current_northward is not None:
        if dll_current is None:
            current_report = {
                "comparable": False,
                "reason": "DLL returned no database average current.",
            }
        else:
            legacy_direction = legacy.current_direction
            dll_direction = float(dll_current["direction"])
            current_report = {
                "comparable": True,
                "eastward": _number_difference(
                    legacy.current_eastward,
                    float(dll_current["eastward_velocity"]),
                ),
                "northward": _number_difference(
                    legacy.current_northward,
                    float(dll_current["northward_velocity"]),
                ),
                "speed": _number_difference(
                    legacy.current_speed,
                    float(dll_current["speed"]),
                ),
                "direction": {
                    "legacy": legacy_direction,
                    "dll": dll_direction,
                    "absolute_difference_degrees": (
                        _angle_difference(dll_direction, legacy_direction)
                        if legacy_direction is not None
                        else None
                    ),
                },
            }

    ssp_report = _compare_ssp(
        legacy.ssp,
        area.get("database_mean_sound_speed_profile") or [],
        ssp_depth_tolerance_meters,
    )

    grade_report = None
    if compare_grade:
        grade_bounds = grid.grade_bounds
        grade = env.query_seabed_grade_grid(
            **grade_bounds,
            columns=grid.columns,
            rows=grid.rows,
            contact_density=contact_density,
            terrain=fallback_terrain,
            terrain_source_id=terrain_source_id,
            when=when,
        )

        dll_matrix = [["Land" for _ in range(grid.columns)] for _ in range(grid.rows)]
        for cell in grade["cells"]:
            row = int(cell["row"])
            column = int(cell["column"])
            dll_matrix[row][column] = _normalize_grade(cell.get("grade"))

        matched = 0
        mismatches: list[dict[str, Any]] = []
        for row in range(grid.rows):
            for column in range(grid.columns):
                legacy_grade = _normalize_grade(grid.grades[row][column])
                dll_grade = _normalize_grade(dll_matrix[row][column])
                if legacy_grade == dll_grade:
                    matched += 1
                elif len(mismatches) < 50:
                    mismatches.append(
                        {
                            "row": row,
                            "column": column,
                            "latitude": grid.latitudes[row],
                            "longitude": grid.longitudes[column],
                            "legacy": legacy_grade,
                            "dll": dll_grade,
                        }
                    )

        total = grid.rows * grid.columns
        grade_report = {
            "rows": grid.rows,
            "columns": grid.columns,
            "matched_cells": matched,
            "total_cells": total,
            "match_percent": (100.0 * matched / total) if total else None,
            "mismatch_count": total - matched,
            "mismatch_examples": mismatches,
            "dll_grade_count": grade.get("grade_count"),
            "dll_no_data_count": grade.get("no_data_count"),
        }

    return {
        "source_status": source_status,
        "legacy_grid": {
            "rows": grid.rows,
            "columns": grid.columns,
            "center_bounds": grid.area_bounds,
            "reconstructed_roi_bounds": grid.grade_bounds,
        },
        "average_depth": _number_difference(
            legacy.average_depth_meters,
            area.get("database_average_depth_meters"),
        ),
        "average_current": current_report,
        "ssp": ssp_report,
        "seabed_grade": grade_report,
        "notes": [
            "AreaEnvironment comparison uses legacy saved cell-center min/max as inclusive DLL grid bounds.",
            "Seabed-grade comparison expands saved cell centers by half a cell so DLL cell centers match legacy centers.",
            "The DLL area API uses explicitly selected sources; it does not automatically merge KHOA/FES or KODC/WOA.",
            "Legacy scalar/current/SSP results can differ if the selected DLL source does not represent the same legacy source-selection path.",
        ],
    }
