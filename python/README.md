# marineenvironment Python package

Python wrapper for the repository's existing `MarineEnvironment.dll`.

The package does not reimplement the marine-environment algorithms in Python.
It loads the same .NET assembly through Python.NET and converts public query
results to Python dictionaries/lists.

## Development install

Build the .NET library first:

```powershell
dotnet build ..\src\MarineEnvironment\MarineEnvironment.csproj -c Release
python -m pip install -e .
```

Then:

```python
from marineenvironment import MarineEnvironment

with MarineEnvironment() as env:
    init = env.initialize(r"D:\MarineEnv\marineenvironment.json")

    result = env.query(
        latitude=35.10,
        longitude=129.05,
        depth=50,
    )

    for value in result["source_values"]:
        print(value["source_id"], value["type"], value["value"], value["unit"])
```

## DLL discovery

The wrapper looks for `MarineEnvironment.dll` in this order:

1. the explicit `dll_path` passed to `MarineEnvironment(...)`,
2. `MARINEENV_DLL_DIR`,
3. a bundled `marineenvironment/lib/MarineEnvironment.dll`,
4. this repository's Release/Debug build output.

For a separately deployed package, either bundle the DLL with
`build_package.py` or set `MARINEENV_DLL_DIR`.

## Build a wheel

From the `python` directory:

```powershell
python -m pip install build
python build_package.py
```

The script builds `MarineEnvironment.dll`, copies the managed DLL and related
build files into the Python package, and creates a wheel under `python/dist`.

The original marine database files and NetCDF-C/HDF5 native runtime are not
embedded in the wheel. Deploy those runtime inputs separately, as with the C#
integration.

## Main wrapper methods

- `initialize(config_path=None)`
- `get_sources()`
- `get_source_status(source_id)`
- `load_source(option)`
- `reload_source(option)`
- `unload_source(source_id)`
- `query(latitude, longitude, depth=None, when=None)`
- `query_source(source_id, latitude, longitude, depth=None, when=None)`
- `query_grid(...)`
- `analyze_area(...)` - 작전구역 평균 수심 / 평균 조류 / 평균 SSP + 운용자 override
- `query_seabed_grade_grid(...)` - VGG terrain source 및 셀별 override 지원
- `close()`

`raw_manager` is available when an advanced caller needs direct access to the
underlying .NET `MarineEnvironmentManager`.


## Function-by-function examples

Runnable examples are under `python/examples/`. They use the common test point
`34.165 N, 128.170 E` and an approximately 20 km x 20 km South Sea area.

When run from this repository, the examples automatically use
`config/marineenvironment.json` unless a config path argument or
`MARINEENV_CONFIG` overrides it:

```powershell
python python\examples\01_initialize.py
python python\examples\03_query_all_point.py
python python\examples\08_query_seabed_grade_20km.py
python python\examples\10_analyze_operation_area.py
python python\examples\11_seabed_cell_override.py
python python\examples\12_compare_legacy_results.py "D:\\legacy-results" --when 2026-09-17T12:00:00
```

See `python/examples/README.md` for the complete list.


## Python SDK 0.2.0 additions

`analyze_area()` exposes the DLL's operation-area analysis API. Source ids are
explicit; this API does not automatically merge KHOA/FES or KODC/WOA products.

```python
result = env.analyze_area(
    min_latitude=34.0,
    max_latitude=34.2,
    min_longitude=128.0,
    max_longitude=128.2,
    bathymetry_source_id="ETOPO1",
    current_source_id="KHOA_DAILY_CURRENT",
    temperature_source_id="KODC_CT_9423",
    salinity_source_id="KODC_SA_9423",
)
```

Cell-level seabed-grade overrides are passed as normal Python dictionaries:

```python
result = env.query_seabed_grade_grid(
    min_latitude=35.0,
    max_latitude=35.01,
    min_longitude=128.6,
    max_longitude=128.61,
    columns=1,
    rows=1,
    terrain_source_id="VGG_ROUGHNESS",
    cell_overrides=[{
        "row": 0,
        "column": 0,
        "contact_density": 2,
        "terrain": "Normal",
        "seabed_material": "Mud100",
    }],
)
```


## Compare with the legacy Python GUI

The legacy GUI writes `avg_current.csv`, `avg_ssp.csv`, and
`seafloor_grade.csv`. Example 12 reads those files, reconstructs the saved
grid coordinates, runs the current DLL against the same grid positions, and
writes a JSON comparison report.

```powershell
python python\examples\12_compare_legacy_results.py `
  "D:\\legacy-results" `
  --config ".\config\marineenvironment.json" `
  --when 2026-09-17T12:00:00
```

Domestic defaults are `BADA2024_BATHYMETRY`, `KHOA_DAILY_CURRENT`,
`KODC_CT_9423`, `KODC_SA_9423`, and `VGG_ROUGHNESS`. Override those
source ids when the legacy run used a different source-selection path.

Use `--skip-grade` to compare average depth/current/SSP before the seabed
sources or VGG runtime are ready.
