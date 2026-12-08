from marineenvironment import MarineEnvironment


with MarineEnvironment() as env:
    # No database source is required when the cell's seabed material,
    # terrain, and contact density are fully supplied by the operator.
    result = env.query_seabed_grade_grid(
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

    cell = result["cells"][0]
    print("grade:", cell["grade"])
    print("source:", cell["source_id"])
    print("contact-density override:", cell["is_contact_density_override"])
    print("terrain override:", cell["is_terrain_override"])
    print("seabed override:", cell["is_seabed_override"])

    # Python reference SEDI_GRADE_TABLE:
    # Mud100 (Idx 5) + Normal terrain + density 2 => D2.
    assert cell["grade"] == "D2"
