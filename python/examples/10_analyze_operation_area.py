from datetime import datetime

from _example_common import EXAMPLE_20KM, get_config_path
from marineenvironment import MarineEnvironment


def first_ready(sources, env_type):
    for source in sources:
        if source["type"] == env_type and source["status"] == "Ready":
            return source["id"]
    return None


config = get_config_path()

with MarineEnvironment() as env:
    env.initialize(config)
    sources = env.get_sources()

    bathymetry = first_ready(sources, "Bathymetry")
    current = first_ready(sources, "Current")
    temperature = first_ready(sources, "Temperature")
    salinity = first_ready(sources, "Salinity")

    kwargs = dict(EXAMPLE_20KM)
    kwargs.update(
        bathymetry_source_id=bathymetry,
        current_source_id=current,
        width=120,
        height=80,
        when=datetime(2026, 9, 17),
    )

    # Mean SSP requires both temperature and salinity sources.
    if temperature and salinity:
        kwargs["temperature_source_id"] = temperature
        kwargs["salinity_source_id"] = salinity

    if not any((bathymetry, current, temperature and salinity)):
        raise SystemExit("No READY source is available for operation-area analysis.")

    result = env.analyze_area(**kwargs)

    print("bathymetry source:", result["bathymetry_source_id"])
    print("average depth:", result["average_depth_meters"])

    current_result = result["average_current"]
    if current_result:
        print(
            "average current:",
            f'{current_result["speed"]:.3f} m/s',
            f'@ {current_result["direction"]:.1f} deg',
            f'(U={current_result["eastward_velocity"]:.3f}, '
            f'V={current_result["northward_velocity"]:.3f})',
        )
    else:
        print("average current: -")

    print("temperature source:", result["temperature_source_id"])
    print("salinity source:", result["salinity_source_id"])
    print("mean SSP layers:", len(result["mean_sound_speed_profile"]))
    for point in result["mean_sound_speed_profile"][:10]:
        print(
            f'  {point["depth_meters"]:7.1f} m  '
            f'{point["sound_speed_meters_per_second"]:8.2f} m/s'
        )
