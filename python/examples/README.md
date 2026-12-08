# MarineEnvironment Python examples

각 파일은 `MarineEnvironment.dll` 공개 기능을 Python에서 호출하는 예제입니다.

예제 좌표는 사용자가 지정한 대략 범위 `33.99~34.34 N, 128.02~128.32 E`의 중심점인
`34.165 N, 128.170 E`를 사용합니다.
영역 예제는 이 중심점을 유지하면서 실제 거리 약 20 km x 20 km가 되도록 조정한
`34.07507~34.25493 N, 128.06131~128.27869 E` 범위를 사용합니다.

패키지를 pip로 설치하지 않아도 저장소 안에서 바로 실행할 수 있도록
각 예제가 `python/src`를 자동으로 찾습니다. 단, Python.NET은 설치되어
있어야 하고 MarineEnvironment.dll은 먼저 Release 또는 Debug로 빌드되어
있어야 합니다.

## 실행

저장소의 기본 설정파일은 `config/marineenvironment.json`입니다.
인자와 `MARINEENV_CONFIG` 환경변수가 없으면 모든 Python 예제가 이 파일을 자동으로 사용합니다.

```powershell
python python\examples\01_initialize.py
python python\examples\03_query_all_point.py
python python\examples\08_query_seabed_grade_20km.py
```

다른 설정파일을 시험할 때만 첫 번째 인수 또는 환경변수로 경로를 덮어쓸 수 있습니다.

```powershell
python python\examples\03_query_all_point.py "E:\MarineDB\marineenvironment.json"

$env:MARINEENV_CONFIG="E:\MarineDB\marineenvironment.json"
python python\examples\03_query_all_point.py
```

## 파일별 기능

- `01_initialize.py` - Initialize
- `02_source_status.py` - GetSources / GetSourceStatus
- `03_query_all_point.py` - Query: 모든 READY 소스의 한 지점 조회
- `04_query_source_current.py` - QuerySource: KHOA 해류 한 소스 조회
- `05_query_source_seabed.py` - QuerySource: 국내 해저저질 원값 + 직접 파생값
- `06_query_grid_bathymetry.py` - QueryGrid: BADA 수심 영역 조회
- `07_query_grid_current.py` - QueryGrid: KHOA 해류 영역/벡터 조회
- `08_query_seabed_grade_20km.py` - QuerySeabedGradeGrid: 약 20 km x 20 km 해저등급 산출
- `09_source_lifecycle.py` - LoadSource / ReloadSource / UnloadSource
- `10_analyze_operation_area.py` - AnalyzeArea: 작전구역 평균 수심/조류/SSP
- `11_seabed_cell_override.py` - 셀별 저질/거침도/접촉물 밀도 override
- `12_compare_legacy_results.py` - 기존 Python 저장 CSV와 DLL 평균수심/조류/SSP/해저등급 비교

`with MarineEnvironment() as env:` 블록이 끝나면 Dispose가 자동 호출됩니다.


## 기존 Python 결과와 비교

기존 GUI에서 결과 저장 후 생성된 폴더를 첫 번째 인수로 지정합니다.

```powershell
python python\examples\12_compare_legacy_results.py `
  "D:\\legacy-results" `
  --config ".\config\marineenvironment.json" `
  --when 2026-09-17T12:00:00
```

기본 source id는 국내 비교 기준입니다. 전역 DB와 비교할 때는
`--bathymetry-source`, `--current-source`, `--temperature-source`,
`--salinity-source`, `--terrain-source`를 해당 설정의 source id로 바꿉니다.

결과는 콘솔 요약과 함께 기본적으로
`<legacy-results>\dll_comparison_report.json`에 저장됩니다.
