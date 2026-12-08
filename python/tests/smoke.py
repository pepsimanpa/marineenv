from datetime import datetime
from pathlib import Path
from tempfile import TemporaryDirectory

from marineenvironment import MarineEnvironment
from marineenvironment.validation import load_legacy_results


def _check_legacy_result_parser() -> None:
    with TemporaryDirectory(prefix="marineenv-legacy-parser-") as temp_dir:
        root = Path(temp_dir)
        (root / "avg_current.csv").write_text(
            "u_mean,v_mean\n0.30000,0.40000\n",
            encoding="utf-8",
        )
        (root / "avg_ssp.csv").write_text(
            "# avg_depth_m,123.400\n"
            "depth_m,sound_speed_m_per_s\n"
            "0,1500\n"
            "50,1490\n",
            encoding="utf-8",
        )
        (root / "seafloor_grade.csv").write_text(
            "lon_min,lon_max,lat_min,lat_max,nx,ny\n"
            "128.1,128.3,35.1,35.2,3,2\n"
            "128.1,128.2,128.3\n"
            "35.2,35.1\n"
            "A1,B1,C1\n"
            "A2,B2,Land\n",
            encoding="utf-8",
        )

        legacy = load_legacy_results(root)
        assert legacy.average_depth_meters == 123.4
        assert abs(legacy.current_speed - 0.5) < 1e-12
        assert legacy.grid.columns == 3
        assert legacy.grid.rows == 2
        assert legacy.grid.grades[0][0] == "A1"

        center = legacy.grid.area_bounds
        assert abs(center["min_latitude"] - 35.1) < 1e-12
        assert abs(center["max_latitude"] - 35.2) < 1e-12
        assert abs(center["min_longitude"] - 128.1) < 1e-12
        assert abs(center["max_longitude"] - 128.3) < 1e-12

        edges = legacy.grid.grade_bounds
        assert abs(edges["min_latitude"] - 35.05) < 1e-12
        assert abs(edges["max_latitude"] - 35.25) < 1e-12
        assert abs(edges["min_longitude"] - 128.05) < 1e-12
        assert abs(edges["max_longitude"] - 128.35) < 1e-12


def main() -> None:
    _check_legacy_result_parser()

    with MarineEnvironment() as env:
        sources = env.get_sources()
        assert sources == [], f"Expected no sources before initialization, got: {sources}"

        result = env.query(latitude=35.1, longitude=129.05, depth=50.0)
        assert abs(result["requested_latitude"] - 35.1) < 1e-9
        assert abs(result["requested_longitude"] - 129.05) < 1e-9
        assert abs(result["requested_depth"] - 50.0) < 1e-9
        assert result["source_values"] == []
        assert result["derived_values"] == []

        # Exercise reflection-based CLR property setters with Python int/float values.
        # There are intentionally no sources loaded; reaching the manager-level
        # "source not found" / "no seabed source" error proves query DTO construction
        # and primitive conversion succeeded first.
        try:
            env.query_grid(
                "MISSING",
                min_latitude=35.0,
                max_latitude=35.2,
                min_longitude=128.6,
                max_longitude=128.8,
                width=40,
                height=30,
            )
        except Exception as exc:
            assert "MISSING" in str(exc)
        else:
            raise AssertionError("Expected missing-source QueryGrid failure")

        try:
            env.query_seabed_grade_grid(
                min_latitude=35.0,
                max_latitude=35.2,
                min_longitude=128.6,
                max_longitude=128.8,
                grid_mode="CellSizeKilometers",
                cell_size_kilometers=2.0,
                contact_density=1,
                terrain="Flat",
            )
        except Exception as exc:
            assert "No READY seabed source" in str(exc)
        else:
            raise AssertionError("Expected no-seabed-source grade-grid failure")

        # Python SDK 0.2: cell-level grade overrides can fully define a cell
        # even when no seabed database is loaded.
        override_grid = env.query_seabed_grade_grid(
            min_latitude=35.0,
            max_latitude=35.01,
            min_longitude=128.6,
            max_longitude=128.61,
            columns=1,
            rows=1,
            cell_overrides=[
                {
                    "row": 0,
                    "column": 0,
                    "contact_density": 2,
                    "terrain": "Normal",
                    "seabed_material": "Mud100",
                }
            ],
        )
        override_cell = override_grid["cells"][0]
        assert override_cell["grade"] == "D2"
        assert override_cell["is_contact_density_override"] is True
        assert override_cell["is_terrain_override"] is True
        assert override_cell["is_seabed_override"] is True

        # Python SDK 0.2: exercise AnalyzeArea through a real temporary KHOA source.
        # A single eastward 1 m/s site is close enough to all 2x2 query cells.
        with TemporaryDirectory(prefix="marineenv-python-khoa-") as temp_dir:
            current_dir = Path(temp_dir)
            current_csv = current_dir / "해양수산부_지능형해상교통정보_수치조류도_2020.csv"
            current_csv.write_text(
                "검색 시간,지점경도,지점위도,유속(cm_s),유향\n"
                "2020-09-17,129.0,35.0,100,90\n",
                encoding="utf-8",
            )

            current_source = env.load_source(
                {
                    "id": "PYTHON_AREA_CURRENT",
                    "type": "Current",
                    "format": "KhoaDailyCurrentCsv",
                    "path": str(current_dir),
                    "max_temporal_offset_days": 7,
                    "max_nearest_distance_km": 30,
                }
            )
            assert current_source["status"] == "Ready", current_source

            area = env.analyze_area(
                min_latitude=34.99,
                max_latitude=35.01,
                min_longitude=128.99,
                max_longitude=129.01,
                current_source_id="PYTHON_AREA_CURRENT",
                width=2,
                height=2,
                when=datetime(2026, 9, 17),
            )
            assert area["average_current"] is not None
            assert abs(area["average_current"]["speed"] - 1.0) < 1e-9
            assert abs(area["average_current"]["direction"] - 90.0) < 1e-9
            assert area["is_average_current_override"] is False

            overridden = env.analyze_area(
                min_latitude=34.99,
                max_latitude=35.01,
                min_longitude=128.99,
                max_longitude=129.01,
                current_source_id="PYTHON_AREA_CURRENT",
                width=2,
                height=2,
                when=datetime(2026, 9, 17),
                average_depth_override=123.0,
                current_speed_override=2.0,
                current_direction_override=225.0,
                ssp_override=[(0.0, 1500.0), {"depth": 50.0, "sound_speed": 1490.0}],
            )
            assert overridden["database_average_current"] is not None
            assert abs(overridden["average_current"]["speed"] - 2.0) < 1e-9
            assert abs(overridden["average_current"]["direction"] - 225.0) < 1e-9
            assert overridden["is_average_current_override"] is True
            assert overridden["average_depth_meters"] == 123.0
            assert overridden["is_average_depth_override"] is True
            assert overridden["is_mean_sound_speed_profile_override"] is True
            assert len(overridden["mean_sound_speed_profile"]) == 2

            assert env.unload_source("PYTHON_AREA_CURRENT") is True

        demo = {
            "id": "PYTHON_SMOKE_DISABLED",
            "type": "Temperature",
            "format": "NetCdf",
            "enabled": False,
            "path": ".",
            "variable": "temperature",
        }

        loaded = env.load_source(demo)
        assert loaded["id"] == "PYTHON_SMOKE_DISABLED"
        assert loaded["status"] == "Disabled"

        reloaded = env.reload_source(demo)
        assert reloaded["status"] == "Disabled"

        assert env.unload_source("PYTHON_SMOKE_DISABLED") is True
        assert env.get_source_status("PYTHON_SMOKE_DISABLED") is None

    print(
        "PASS: Python.NET loaded MarineEnvironment.dll, Query() converted results, "
        "AnalyzeArea/cell overrides and legacy-result parsing worked, and source lifecycle APIs worked through the Python wrapper."
    )


if __name__ == "__main__":
    main()
