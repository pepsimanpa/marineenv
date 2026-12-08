using System;
using System.Collections.Generic;
using MarineEnvironment.Models;

namespace MarineEnvironment
{
    public sealed partial class MarineEnvironmentManager
    {
        /// <summary>
        /// Calculates representative values over a rectangular operation area.
        ///
        /// Average depth is the arithmetic mean of valid water-depth cells after the source
        /// vertical convention is converted to positive-down meters. Average current is a
        /// vector mean: cell speed/direction values are converted to east/north components,
        /// U and V are averaged independently, then representative speed/direction is rebuilt.
        ///
        /// Temperature/salinity source ids are accepted now so the same API can be extended
        /// with mean SSP without introducing a second area-query contract.
        /// </summary>
        public AreaEnvironmentResult AnalyzeArea(AreaEnvironmentQuery query)
        {
            lock (_querySync)
            {
                if (query == null)
                    throw new ArgumentNullException(nameof(query));
                ValidateAreaEnvironmentQuery(query);
                ThrowIfDisposed();

                double? averageDepth = null;
                var bathymetrySampleCount = 0;
                AreaCurrentSummary? averageCurrent = null;

                if (!string.IsNullOrWhiteSpace(query.BathymetrySourceId))
                {
                    var source = GetReadySource(query.BathymetrySourceId!);
                    if (source.Type != EnvironmentType.Bathymetry)
                        throw new ArgumentException(
                            $"Area bathymetry source '{query.BathymetrySourceId}' is {source.Type}, not Bathymetry.",
                            nameof(query));

                    var grid = source.QueryGrid(BuildAreaGridQuery(query, null));
                    averageDepth = CalculateAverageDepth(grid, out bathymetrySampleCount);
                }

                if (!string.IsNullOrWhiteSpace(query.CurrentSourceId))
                {
                    var source = GetReadySource(query.CurrentSourceId!);
                    if (source.Type != EnvironmentType.Current)
                        throw new ArgumentException(
                            $"Area current source '{query.CurrentSourceId}' is {source.Type}, not Current.",
                            nameof(query));

                    var grid = source.QueryGrid(BuildAreaGridQuery(query, null));
                    averageCurrent = CalculateAverageCurrent(grid);
                }

                return new AreaEnvironmentResult
                {
                    MinLatitude = query.MinLatitude,
                    MaxLatitude = query.MaxLatitude,
                    MinLongitude = query.MinLongitude,
                    MaxLongitude = query.MaxLongitude,
                    DateTime = query.DateTime,
                    BathymetrySourceId = query.BathymetrySourceId,
                    AverageDepthMeters = averageDepth,
                    BathymetrySampleCount = bathymetrySampleCount,
                    AverageCurrent = averageCurrent
                };
            }
        }

        private static GridQuery BuildAreaGridQuery(AreaEnvironmentQuery query, double? depth)
        {
            return new GridQuery
            {
                MinLatitude = query.MinLatitude,
                MaxLatitude = query.MaxLatitude,
                MinLongitude = query.MinLongitude,
                MaxLongitude = query.MaxLongitude,
                Depth = depth,
                DateTime = query.DateTime,
                Width = query.Width,
                Height = query.Height,
                Sampling = query.Sampling,
                ResolutionMode = GridResolutionMode.Custom
            };
        }

        private static double? CalculateAverageDepth(GridResult grid, out int sampleCount)
        {
            sampleCount = 0;
            if (grid.Type != EnvironmentType.Bathymetry)
                throw new ArgumentException("Average-depth calculation requires a Bathymetry grid.", nameof(grid));

            var convention = ReadVerticalConvention(grid.Metadata);
            if (convention == VerticalConvention.Unspecified)
                throw new InvalidOperationException(
                    $"Bathymetry source '{grid.SourceId}' must declare verticalConvention for area-average depth.");

            var sum = 0.0;
            foreach (var raw in grid.Values)
            {
                if (!raw.HasValue || double.IsNaN(raw.Value) || double.IsInfinity(raw.Value))
                    continue;

                var depth = convention == VerticalConvention.ElevationPositiveUp
                    ? -raw.Value
                    : raw.Value;

                // Land/shoreline and invalid non-positive water depths do not contribute.
                if (depth <= 0.0 || double.IsNaN(depth) || double.IsInfinity(depth))
                    continue;

                sum += depth;
                sampleCount++;
            }

            return sampleCount == 0 ? (double?)null : sum / sampleCount;
        }

        private static AreaCurrentSummary? CalculateAverageCurrent(GridResult grid)
        {
            if (grid.Type != EnvironmentType.Current)
                throw new ArgumentException("Average-current calculation requires a Current grid.", nameof(grid));
            if (grid.Directions == null)
                throw new InvalidOperationException(
                    $"Current source '{grid.SourceId}' does not provide grid directions required for vector averaging.");
            if (grid.Directions.Length != grid.Values.Length)
                throw new InvalidOperationException(
                    $"Current source '{grid.SourceId}' returned mismatched speed/direction raster lengths.");

            var eastwardSum = 0.0;
            var northwardSum = 0.0;
            var count = 0;

            for (var i = 0; i < grid.Values.Length; i++)
            {
                var speedValue = grid.Values[i];
                var directionValue = grid.Directions[i];
                if (!speedValue.HasValue || !directionValue.HasValue)
                    continue;

                var speed = speedValue.Value;
                var direction = directionValue.Value;
                if (double.IsNaN(speed) || double.IsInfinity(speed)
                    || double.IsNaN(direction) || double.IsInfinity(direction)
                    || speed < 0.0)
                {
                    continue;
                }

                var radians = direction * Math.PI / 180.0;
                eastwardSum += speed * Math.Sin(radians);
                northwardSum += speed * Math.Cos(radians);
                count++;
            }

            if (count == 0)
                return null;

            var eastward = eastwardSum / count;
            var northward = northwardSum / count;
            var representativeSpeed = Math.Sqrt((eastward * eastward) + (northward * northward));
            var directionDegrees = representativeSpeed < 1e-12
                ? 0.0
                : (Math.Atan2(eastward, northward) * 180.0 / Math.PI + 360.0) % 360.0;

            if (representativeSpeed < 1e-12)
                eastward = northward = representativeSpeed = 0.0;

            return new AreaCurrentSummary
            {
                SourceId = grid.SourceId,
                EastwardVelocity = eastward,
                NorthwardVelocity = northward,
                Speed = representativeSpeed,
                Direction = directionDegrees,
                SampleCount = count
            };
        }

        private static VerticalConvention ReadVerticalConvention(IReadOnlyDictionary<string, object?>? metadata)
        {
            if (metadata == null
                || !metadata.TryGetValue("verticalConvention", out var raw)
                || raw == null)
            {
                return VerticalConvention.Unspecified;
            }

            return Enum.TryParse(raw.ToString(), true, out VerticalConvention convention)
                ? convention
                : VerticalConvention.Unspecified;
        }

        private static void ValidateAreaEnvironmentQuery(AreaEnvironmentQuery query)
        {
            if (query.MinLatitude < -90 || query.MaxLatitude > 90 || query.MinLatitude >= query.MaxLatitude)
                throw new ArgumentException("Invalid area latitude bounds.", nameof(query));
            if (query.MinLongitude < -360 || query.MaxLongitude > 360 || query.MinLongitude >= query.MaxLongitude)
                throw new ArgumentException("Invalid area longitude bounds.", nameof(query));
            if (query.Width < 2 || query.Width > 2048)
                throw new ArgumentOutOfRangeException(nameof(query.Width), "Area width must be between 2 and 2048.");
            if (query.Height < 2 || query.Height > 2048)
                throw new ArgumentOutOfRangeException(nameof(query.Height), "Area height must be between 2 and 2048.");

            var cellCount = (long)query.Width * query.Height;
            if (cellCount > 1_000_000)
                throw new ArgumentOutOfRangeException(nameof(query), "Area analysis is limited to 1,000,000 raster cells.");

            if (string.IsNullOrWhiteSpace(query.BathymetrySourceId)
                && string.IsNullOrWhiteSpace(query.CurrentSourceId)
                && string.IsNullOrWhiteSpace(query.TemperatureSourceId)
                && string.IsNullOrWhiteSpace(query.SalinitySourceId))
            {
                throw new ArgumentException("At least one area-analysis source id is required.", nameof(query));
            }
        }
    }
}
