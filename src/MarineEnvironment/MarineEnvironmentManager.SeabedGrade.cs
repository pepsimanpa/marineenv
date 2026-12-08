using System;
using System.Collections.Generic;
using System.Linq;
using MarineEnvironment.Configuration;
using MarineEnvironment.Models;
using MarineEnvironment.Sources;
using MarineEnvironment.Sources.Shom;

namespace MarineEnvironment
{
    public sealed partial class MarineEnvironmentManager
    {
        /// <summary>
        /// Splits the requested rectangle into analysis cells and calculates one seabed grade
        /// per cell center. READY seabed sources are tried in ascending config priority.
        ///
        /// Effective per-cell inputs use this precedence:
        /// operator cell override -> configured VGG/roughness source -> query fallback Terrain,
        /// and operator ContactDensity -> query fallback ContactDensity.
        /// A SeabedMaterial override bypasses source sediment mapping only for that cell.
        /// </summary>
        public SeabedGradeGridResult QuerySeabedGradeGrid(SeabedGradeGridQuery query)
        {
            lock (_querySync)
            {
                if (query == null)
                    throw new ArgumentNullException(nameof(query));
                ValidateSeabedGradeQuery(query);
                ThrowIfDisposed();

                SeabedSourceCandidate[] sources;
                Dictionary<string, SeabedMappingLookup> mappings;
                lock (_sync)
                {
                    sources = _sources.Values
                        .Where(x => x.Status == SourceStatus.Ready && x.Type == EnvironmentType.Seabed)
                        .Select(x => new SeabedSourceCandidate(
                            x,
                            _sourcePriorities.TryGetValue(x.Id, out var p) ? p : 100))
                        .OrderBy(x => x.Priority)
                        .ThenBy(x => x.Source.Id, StringComparer.OrdinalIgnoreCase)
                        .ToArray();
                    mappings = new Dictionary<string, SeabedMappingLookup>(
                        _seabedMappings, StringComparer.OrdinalIgnoreCase);
                }

                ResolveAnalysisGrid(query, out var columns, out var rows);
                var overrides = BuildOverrideMap(query, columns, rows);

                IEnvironmentDataSource? terrainSource = null;
                if (!string.IsNullOrWhiteSpace(query.TerrainSourceId))
                {
                    terrainSource = GetReadySource(query.TerrainSourceId!);
                    if (terrainSource.Type != EnvironmentType.SeabedRoughness)
                    {
                        throw new ArgumentException(
                            $"Terrain source '{query.TerrainSourceId}' is {terrainSource.Type}, not SeabedRoughness.",
                            nameof(query));
                    }
                }

                if (sources.Length == 0 && !overrides.Values.Any(x => x.SeabedMaterial.HasValue))
                    throw new InvalidOperationException("No READY seabed source is configured.");

                var dLat = (query.MaxLatitude - query.MinLatitude) / rows;
                var dLon = (query.MaxLongitude - query.MinLongitude) / columns;
                var terrainGrid = terrainSource == null
                    ? null
                    : QueryTerrainGrid(terrainSource, query, columns, rows, dLat, dLon);

                var cells = new SeabedGradeCell[checked(columns * rows)];
                for (var row = 0; row < rows; row++)
                {
                    var cellMaxLat = query.MaxLatitude - (row * dLat);
                    var cellMinLat = cellMaxLat - dLat;
                    var centerLat = (cellMinLat + cellMaxLat) / 2.0;

                    for (var column = 0; column < columns; column++)
                    {
                        var cellMinLon = query.MinLongitude + (column * dLon);
                        var cellMaxLon = cellMinLon + dLon;
                        var centerLon = (cellMinLon + cellMaxLon) / 2.0;

                        overrides.TryGetValue((row, column), out var cellOverride);

                        var contactDensity = cellOverride?.ContactDensity ?? query.ContactDensity;
                        var terrain = query.Terrain;
                        var terrainSourceId = (string?)null;

                        if (terrainGrid != null
                            && TryReadTerrain(terrainGrid, centerLat, centerLon, out var terrainFromSource))
                        {
                            terrain = terrainFromSource;
                            terrainSourceId = query.TerrainSourceId;
                        }

                        if (cellOverride?.Terrain.HasValue == true)
                        {
                            terrain = cellOverride.Terrain.Value;
                            terrainSourceId = "OPERATOR_OVERRIDE";
                        }

                        cells[(row * columns) + column] = CalculateSeabedGradeCell(
                            row, column,
                            cellMinLat, cellMaxLat, cellMinLon, cellMaxLon,
                            centerLat, centerLon,
                            query, sources, mappings,
                            cellOverride,
                            contactDensity,
                            terrain,
                            terrainSourceId);
                    }
                }

                return new SeabedGradeGridResult
                {
                    MinLatitude = query.MinLatitude,
                    MaxLatitude = query.MaxLatitude,
                    MinLongitude = query.MinLongitude,
                    MaxLongitude = query.MaxLongitude,
                    Columns = columns,
                    Rows = rows,
                    GridMode = query.GridMode,
                    RequestedCellSizeKilometers = query.GridMode == SeabedGradeGridMode.CellSizeKilometers
                        ? query.CellSizeKilometers : null,
                    ContactDensity = query.ContactDensity,
                    Terrain = query.Terrain,
                    TerrainSourceId = query.TerrainSourceId,
                    Cells = cells
                };
            }
        }

        private static SeabedGradeCell CalculateSeabedGradeCell(
            int row, int column,
            double minLat, double maxLat, double minLon, double maxLon,
            double centerLat, double centerLon,
            SeabedGradeGridQuery query,
            IReadOnlyList<SeabedSourceCandidate> sources,
            IReadOnlyDictionary<string, SeabedMappingLookup> mappings,
            SeabedGradeCellOverride? cellOverride,
            int contactDensity,
            SeabedTerrain terrain,
            string? terrainSourceId)
        {
            if (cellOverride?.SeabedMaterial.HasValue == true)
            {
                if (!SeabedGradeCatalog.TryResolveMaterial(
                    cellOverride.SeabedMaterial.Value,
                    out var overrideSeabed,
                    out var overrideMud,
                    out var overrideSand,
                    out var overrideBurial,
                    out var overrideClassification))
                {
                    return EmptyCell(
                        row, column, minLat, maxLat, minLon, maxLon, centerLat, centerLon,
                        contactDensity, terrain, terrainSourceId, cellOverride,
                        "Operator seabed material override is invalid.");
                }

                if (!SeabedGradeCatalog.TryCalculate(
                    overrideSeabed, overrideMud, overrideSand, overrideBurial,
                    terrain, contactDensity,
                    out var overrideGrade, out var overrideGradeIndex, out var overrideBucket))
                {
                    return EmptyCell(
                        row, column, minLat, maxLat, minLon, maxLon, centerLat, centerLon,
                        contactDensity, terrain, terrainSourceId, cellOverride,
                        "Operator seabed material override does not match the grade table.");
                }

                return new SeabedGradeCell
                {
                    Row = row,
                    Column = column,
                    MinLatitude = minLat,
                    MaxLatitude = maxLat,
                    MinLongitude = minLon,
                    MaxLongitude = maxLon,
                    CenterLatitude = centerLat,
                    CenterLongitude = centerLon,
                    SourceId = "OPERATOR_OVERRIDE",
                    SourcePriority = 0,
                    SourceCode = ((int)cellOverride.SeabedMaterial.Value).ToString(
                        System.Globalization.CultureInfo.InvariantCulture),
                    SourceClassification = overrideClassification,
                    MappingTableId = "OPERATOR_SEABED_MATERIAL_V1",
                    Seabed = overrideSeabed,
                    MudPercent = overrideMud,
                    SandPercent = overrideSand,
                    BurialRatePercent = overrideBurial,
                    ContactDensity = contactDensity,
                    Terrain = terrain,
                    TerrainSourceId = terrainSourceId,
                    IsContactDensityOverride = cellOverride.ContactDensity.HasValue,
                    IsTerrainOverride = cellOverride.Terrain.HasValue,
                    IsSeabedOverride = true,
                    Grade = overrideGrade,
                    GradeIndex = overrideGradeIndex,
                    GradeBucket = overrideBucket
                };
            }

            foreach (var candidate in sources)
            {
                var sourceValue = candidate.Source.Query(new EnvironmentQuery
                {
                    Latitude = centerLat,
                    Longitude = centerLon,
                    DateTime = query.DateTime,
                    Sampling = query.Sampling
                });

                if (sourceValue == null)
                    continue;

                var derived = new List<EnvironmentValue>();
                AppendDirectDerivedValues(sourceValue, mappings, derived);

                string seabed;
                double? mud;
                double? sand;
                double burial;
                string mappingId;
                string sourceCode;
                string sourceClass;

                var korea = derived.Select(x => x.Value).OfType<KoreaSedimentDerivedValue>().FirstOrDefault();
                var shom = derived.Select(x => x.Value).OfType<SeabedDerivedValue>().FirstOrDefault();

                if (korea != null)
                {
                    seabed = korea.Seabed;
                    mud = korea.MudPercent;
                    sand = korea.SandPercent;
                    burial = korea.BurialRatePercent;
                    mappingId = korea.MappingTableId;
                    sourceCode = korea.OriginalCode;
                    sourceClass = korea.OriginalClassification;
                }
                else if (shom != null)
                {
                    seabed = shom.Seabed;
                    mud = shom.MudPercent;
                    sand = shom.SandPercent;
                    burial = shom.BurialRatePercent;
                    mappingId = shom.MappingTableId;
                    sourceCode = sourceValue.Value is SeabedValue raw ? raw.Code : string.Empty;
                    sourceClass = shom.ShomOriginalClassification;
                }
                else
                {
                    continue;
                }

                if (!SeabedGradeCatalog.TryCalculate(
                    seabed, mud, sand, burial, terrain, contactDensity,
                    out var grade, out var gradeIndex, out var bucket))
                {
                    return EmptyCell(
                        row, column, minLat, maxLat, minLon, maxLon, centerLat, centerLon,
                        contactDensity, terrain, terrainSourceId, cellOverride,
                        $"Mapped seabed from {candidate.Source.Id} does not match the grade table.");
                }

                return new SeabedGradeCell
                {
                    Row = row,
                    Column = column,
                    MinLatitude = minLat,
                    MaxLatitude = maxLat,
                    MinLongitude = minLon,
                    MaxLongitude = maxLon,
                    CenterLatitude = centerLat,
                    CenterLongitude = centerLon,
                    SourceId = candidate.Source.Id,
                    SourcePriority = candidate.Priority,
                    SourceCode = sourceCode,
                    SourceClassification = sourceClass,
                    MappingTableId = mappingId,
                    Seabed = seabed,
                    MudPercent = mud,
                    SandPercent = sand,
                    BurialRatePercent = burial,
                    ContactDensity = contactDensity,
                    Terrain = terrain,
                    TerrainSourceId = terrainSourceId,
                    IsContactDensityOverride = cellOverride?.ContactDensity.HasValue == true,
                    IsTerrainOverride = cellOverride?.Terrain.HasValue == true,
                    IsSeabedOverride = false,
                    Grade = grade,
                    GradeIndex = gradeIndex,
                    GradeBucket = bucket
                };
            }

            return EmptyCell(
                row, column, minLat, maxLat, minLon, maxLon, centerLat, centerLon,
                contactDensity, terrain, terrainSourceId, cellOverride,
                "No configured seabed source has data at the cell center.");
        }

        private static SeabedGradeCell EmptyCell(
            int row, int column,
            double minLat, double maxLat, double minLon, double maxLon,
            double centerLat, double centerLon,
            int contactDensity,
            SeabedTerrain terrain,
            string? terrainSourceId,
            SeabedGradeCellOverride? cellOverride,
            string reason)
        {
            return new SeabedGradeCell
            {
                Row = row,
                Column = column,
                MinLatitude = minLat,
                MaxLatitude = maxLat,
                MinLongitude = minLon,
                MaxLongitude = maxLon,
                CenterLatitude = centerLat,
                CenterLongitude = centerLon,
                ContactDensity = contactDensity,
                Terrain = terrain,
                TerrainSourceId = terrainSourceId,
                IsContactDensityOverride = cellOverride?.ContactDensity.HasValue == true,
                IsTerrainOverride = cellOverride?.Terrain.HasValue == true,
                IsSeabedOverride = cellOverride?.SeabedMaterial.HasValue == true,
                NoDataReason = reason
            };
        }

        private static GridResult QueryTerrainGrid(
            IEnvironmentDataSource terrainSource,
            SeabedGradeGridQuery query,
            int columns,
            int rows,
            double dLat,
            double dLon)
        {
            var minLat = query.MinLatitude + (dLat / 2.0);
            var maxLat = query.MaxLatitude - (dLat / 2.0);
            var minLon = query.MinLongitude + (dLon / 2.0);
            var maxLon = query.MaxLongitude - (dLon / 2.0);

            ExpandDegenerateRange(ref minLat, ref maxLat, dLat);
            ExpandDegenerateRange(ref minLon, ref maxLon, dLon);

            return terrainSource.QueryGrid(new GridQuery
            {
                MinLatitude = minLat,
                MaxLatitude = maxLat,
                MinLongitude = minLon,
                MaxLongitude = maxLon,
                DateTime = query.DateTime,
                Width = Math.Max(2, columns),
                Height = Math.Max(2, rows),
                Sampling = query.Sampling,
                ResolutionMode = GridResolutionMode.Custom
            });
        }

        private static void ExpandDegenerateRange(ref double min, ref double max, double cellSpan)
        {
            if (max > min)
                return;

            var center = (min + max) / 2.0;
            var epsilon = Math.Max(1e-9, Math.Abs(cellSpan) * 1e-6);
            min = center - epsilon;
            max = center + epsilon;
        }

        private static bool TryReadTerrain(
            GridResult terrainGrid,
            double latitude,
            double longitude,
            out SeabedTerrain terrain)
        {
            terrain = SeabedTerrain.Flat;
            if (terrainGrid.Values.Length == 0
                || terrainGrid.Latitudes.Length == 0
                || terrainGrid.Longitudes.Length == 0)
            {
                return false;
            }

            var row = FindNearestCoordinateIndex(terrainGrid.Latitudes, latitude);
            var column = FindNearestCoordinateIndex(terrainGrid.Longitudes, longitude);
            var index = (row * terrainGrid.Width) + column;
            if ((uint)index >= (uint)terrainGrid.Values.Length)
                return false;

            var value = terrainGrid.Values[index];
            if (!value.HasValue || double.IsNaN(value.Value) || double.IsInfinity(value.Value))
                return false;

            var rounded = (int)Math.Round(value.Value);
            switch (rounded)
            {
                case 1: terrain = SeabedTerrain.Flat; return true;
                case 2: terrain = SeabedTerrain.Normal; return true;
                case 3: terrain = SeabedTerrain.Rough; return true;
                default: return false;
            }
        }

        private static int FindNearestCoordinateIndex(double[] values, double target)
        {
            var bestIndex = 0;
            var bestDistance = double.PositiveInfinity;
            for (var i = 0; i < values.Length; i++)
            {
                var distance = Math.Abs(values[i] - target);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    bestIndex = i;
                }
            }
            return bestIndex;
        }

        private static Dictionary<(int Row, int Column), SeabedGradeCellOverride> BuildOverrideMap(
            SeabedGradeGridQuery query,
            int columns,
            int rows)
        {
            var map = new Dictionary<(int Row, int Column), SeabedGradeCellOverride>();
            foreach (var item in query.CellOverrides ?? Array.Empty<SeabedGradeCellOverride>())
            {
                if ((uint)item.Row >= (uint)rows || (uint)item.Column >= (uint)columns)
                    throw new ArgumentOutOfRangeException(
                        nameof(query.CellOverrides),
                        $"Cell override ({item.Row}, {item.Column}) is outside the {rows} x {columns} analysis grid.");
                if (item.ContactDensity.HasValue
                    && (item.ContactDensity.Value < 1 || item.ContactDensity.Value > 3))
                {
                    throw new ArgumentOutOfRangeException(
                        nameof(query.CellOverrides),
                        $"Cell override ({item.Row}, {item.Column}) ContactDensity must be 1, 2, or 3.");
                }
                if (item.Terrain.HasValue && !Enum.IsDefined(typeof(SeabedTerrain), item.Terrain.Value))
                    throw new ArgumentOutOfRangeException(nameof(query.CellOverrides), "Cell override Terrain is invalid.");
                if (item.SeabedMaterial.HasValue
                    && !Enum.IsDefined(typeof(OperationalSeabedMaterial), item.SeabedMaterial.Value))
                {
                    throw new ArgumentOutOfRangeException(nameof(query.CellOverrides), "Cell override SeabedMaterial is invalid.");
                }
                if (!map.TryAdd((item.Row, item.Column), item))
                    throw new ArgumentException(
                        $"Duplicate cell override for ({item.Row}, {item.Column}).",
                        nameof(query.CellOverrides));
            }
            return map;
        }

        private static void ResolveAnalysisGrid(
            SeabedGradeGridQuery query, out int columns, out int rows)
        {
            if (query.GridMode == SeabedGradeGridMode.CellCount)
            {
                columns = query.Columns;
                rows = query.Rows;
            }
            else
            {
                var midLat = (query.MinLatitude + query.MaxLatitude) / 2.0;
                var midLon = (query.MinLongitude + query.MaxLongitude) / 2.0;
                var widthKm = HaversineKilometers(midLat, query.MinLongitude, midLat, query.MaxLongitude);
                var heightKm = HaversineKilometers(query.MinLatitude, midLon, query.MaxLatitude, midLon);
                columns = Math.Max(1, (int)Math.Ceiling(widthKm / query.CellSizeKilometers));
                rows = Math.Max(1, (int)Math.Ceiling(heightKm / query.CellSizeKilometers));
            }

            const int maxCells = 100000;
            if ((long)columns * rows > maxCells)
                throw new ArgumentOutOfRangeException(nameof(query),
                    $"Analysis grid is too large ({columns} x {rows}). Maximum is {maxCells:N0} cells.");
        }

        private static void ValidateSeabedGradeQuery(SeabedGradeGridQuery query)
        {
            if (query.MinLatitude < -90 || query.MaxLatitude > 90 || query.MinLatitude >= query.MaxLatitude)
                throw new ArgumentException("Invalid latitude bounds.", nameof(query));
            if (query.MinLongitude < -360 || query.MaxLongitude > 360 || query.MinLongitude >= query.MaxLongitude)
                throw new ArgumentException("Invalid longitude bounds.", nameof(query));
            if (query.ContactDensity < 1 || query.ContactDensity > 3)
                throw new ArgumentOutOfRangeException(nameof(query.ContactDensity), "ContactDensity must be 1, 2, or 3.");
            if (!Enum.IsDefined(typeof(SeabedTerrain), query.Terrain))
                throw new ArgumentOutOfRangeException(nameof(query.Terrain));
            if (query.GridMode == SeabedGradeGridMode.CellCount
                && (query.Columns <= 0 || query.Rows <= 0))
                throw new ArgumentOutOfRangeException(nameof(query), "Columns and Rows must be positive.");
            if (query.GridMode == SeabedGradeGridMode.CellSizeKilometers
                && (query.CellSizeKilometers <= 0 || double.IsNaN(query.CellSizeKilometers)
                    || double.IsInfinity(query.CellSizeKilometers)))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(query.CellSizeKilometers),
                    "CellSizeKilometers must be a positive finite value.");
            }
        }

        private static double HaversineKilometers(double lat1, double lon1, double lat2, double lon2)
        {
            const double radiusKm = 6371.0088;
            var rad = Math.PI / 180.0;
            var dLat = (lat2 - lat1) * rad;
            var dLon = (lon2 - lon1) * rad;
            var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
                + Math.Cos(lat1 * rad) * Math.Cos(lat2 * rad)
                * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
            return 2 * radiusKm * Math.Asin(Math.Min(1, Math.Sqrt(a)));
        }

        private sealed class SeabedSourceCandidate
        {
            public SeabedSourceCandidate(IEnvironmentDataSource source, int priority)
            {
                Source = source;
                Priority = priority;
            }

            public IEnvironmentDataSource Source { get; }
            public int Priority { get; }
        }
    }
}
