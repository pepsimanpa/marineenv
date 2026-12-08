using System;
using System.Collections.Generic;
using System.Linq;

namespace MarineEnvironment.Models
{
    public enum EnvironmentType
    {
        Bathymetry,
        Temperature,
        Salinity,
        Current,
        Tss,
        Turbidity,
        Porosity,
        Seabed,
        BurialRate,
        ContactDensity,
        SeabedRoughness,
        SeabedGrade,
        Unknown
    }

    public enum DataSourceFormat
    {
        NetCdf,
        /// <summary>KODC/NIFS 37-slot, 10-day climatology NetCDF for CT/SA.</summary>
        KodcClimatology,
        /// <summary>BADA2024 paired LAT/LON/MSL bathymetry point-cloud NetCDF.</summary>
        BadaBathymetry,
        Fes2014Current,
        KhoaDailyCurrentCsv,
        ShomSeabed,
        /// <summary>
        /// GOCI-II L2 LA TSS mosaic input. Multiple observations are aggregated as a
        /// representative TSS source value; turbidity is exposed separately as a derived result.
        /// </summary>
        Goci2Tss,
        /// <summary>VGG seafloor roughness grid classified into Flat/Normal/Rough terrain.</summary>
        VggRoughness,
        /// <summary>Independent Korean deposit polygon source; raw codes are case-sensitive.</summary>
        KoreaSediment
    }

    public enum SourceStatus
    {
        NotInitialized,
        Ready,
        Disabled,
        FileNotFound,
        InvalidConfiguration,
        NativeLibraryUnavailable,
        Error
    }

    /// <summary>
    /// Describes the sign convention of a source-native vertical value.
    /// MarineEnvironment preserves the source numeric value; this metadata tells
    /// callers how to interpret its sign.
    /// </summary>
    public enum VerticalConvention
    {
        /// <summary>No convention was declared in configuration.</summary>
        Unspecified,
        /// <summary>Elevation/relief: positive upward, so seabed is normally negative.</summary>
        ElevationPositiveUp,
        /// <summary>Depth: positive downward, so water depth is normally positive.</summary>
        DepthPositiveDown
    }

    public enum SpatialSampling
    {
        Nearest
    }

    /// <summary>
    /// Controls how QueryGrid chooses its output raster geometry.
    /// Custom preserves the caller-provided Width/Height behavior.
    /// SourceNative asks gridded sources to return the source-native cells that fall
    /// inside the requested bounds. Vector/categorical or point-cloud sources may fall
    /// back to a display raster because they do not have a regular native raster.
    /// </summary>
    public enum GridResolutionMode
    {
        Custom,
        SourceNative
    }

    public sealed class EnvironmentQuery
    {
        public double Latitude { get; init; }
        public double Longitude { get; init; }
        public double? Depth { get; init; }
        public DateTime? DateTime { get; init; }
        public SpatialSampling Sampling { get; init; } = SpatialSampling.Nearest;
    }

    /// <summary>
    /// Result returned when a point is queried against all READY data sources.
    /// Requested coordinates are kept separately from the source-native coordinates
    /// reported by each EnvironmentValue.
    /// </summary>
    public sealed class EnvironmentQueryResult
    {
        public double RequestedLatitude { get; init; }
        public double RequestedLongitude { get; init; }
        public double? RequestedDepth { get; init; }
        public DateTime? RequestedDateTime { get; init; }
        public SpatialSampling Sampling { get; init; } = SpatialSampling.Nearest;

        /// <summary>Values read from configured source databases/products.</summary>
        public IReadOnlyList<EnvironmentValue> SourceValues { get; init; } = Array.Empty<EnvironmentValue>();

        /// <summary>
        /// Values calculated by MarineEnvironment from one or more source values.
        /// Derived values are returned during the same Query call; callers do not need
        /// to inspect source-specific metadata or recalculate project models.
        /// </summary>
        public IReadOnlyList<EnvironmentValue> DerivedValues { get; init; } = Array.Empty<EnvironmentValue>();

        /// <summary>
        /// Compatibility view containing SourceValues followed by DerivedValues.
        /// Prefer SourceValues and DerivedValues in new integrations.
        /// </summary>
        public IReadOnlyList<EnvironmentValue> Values => SourceValues.Concat(DerivedValues).ToArray();

        public int SourceCount => SourceValues.Count;
        public int DerivedCount => DerivedValues.Count;
        public int Count => SourceCount + DerivedCount;
    }

    /// <summary>
    /// Result for one named source. SourceValue preserves the DB/product value and
    /// DerivedValues contains project-calculated values directly attributable to it.
    /// </summary>
    public sealed class EnvironmentSourceQueryResult
    {
        public string SourceId { get; init; } = string.Empty;
        public EnvironmentValue? SourceValue { get; init; }
        public IReadOnlyList<EnvironmentValue> DerivedValues { get; init; } = Array.Empty<EnvironmentValue>();
    }

    public sealed class GridQuery
    {
        public double MinLatitude { get; init; }
        public double MaxLatitude { get; init; }
        public double MinLongitude { get; init; }
        public double MaxLongitude { get; init; }
        public double? Depth { get; init; }
        public DateTime? DateTime { get; init; }
        public int Width { get; init; } = 480;
        public int Height { get; init; } = 300;
        public SpatialSampling Sampling { get; init; } = SpatialSampling.Nearest;
        public GridResolutionMode ResolutionMode { get; init; } = GridResolutionMode.Custom;
    }

    public sealed class GridResult
    {
        public string SourceId { get; init; } = string.Empty;
        public EnvironmentType Type { get; init; }
        public int Width { get; init; }
        public int Height { get; init; }
        public double[] Latitudes { get; init; } = Array.Empty<double>();
        public double[] Longitudes { get; init; } = Array.Empty<double>();
        public double?[] Values { get; init; } = Array.Empty<double?>();

        /// <summary>Optional row-major direction values in degrees, used by vector fields such as currents.</summary>
        public double?[]? Directions { get; init; }

        /// <summary>
        /// Optional current vectors at source-native coordinates. Point-cloud sources can populate
        /// this independently of the display raster so vector arrows are not fabricated at raster cells.
        /// </summary>
        public IReadOnlyList<CurrentVectorSample>? CurrentVectors { get; init; }

        /// <summary>Optional row-major labels for categorical grids such as seabed sediment classes.</summary>
        public string?[]? Labels { get; init; }

        public string? Unit { get; init; }
        public double? Depth { get; init; }
        public DateTime? DateTime { get; init; }
        public string? Variable { get; init; }
        public double? Minimum { get; init; }
        public double? Maximum { get; init; }
        public IReadOnlyDictionary<string, object?>? Metadata { get; init; }

        public double? GetValue(int row, int column)
        {
            ValidateCell(row, column);
            return Values[(row * Width) + column];
        }

        public double? GetDirection(int row, int column)
        {
            ValidateCell(row, column);
            return Directions == null ? null : Directions[(row * Width) + column];
        }

        public string? GetLabel(int row, int column)
        {
            ValidateCell(row, column);
            return Labels == null ? null : Labels[(row * Width) + column];
        }

        private void ValidateCell(int row, int column)
        {
            if ((uint)row >= (uint)Height)
                throw new ArgumentOutOfRangeException(nameof(row));
            if ((uint)column >= (uint)Width)
                throw new ArgumentOutOfRangeException(nameof(column));
        }
    }

    public sealed record EnvironmentValue(
        string SourceId,
        EnvironmentType Type,
        object? Value,
        string? Unit,
        double Latitude,
        double Longitude,
        double? Depth,
        DateTime? DateTime,
        string? Variable = null,
        IReadOnlyDictionary<string, object?>? Metadata = null);

    public sealed record SourceState(
        string Id,
        EnvironmentType Type,
        SourceStatus Status,
        string? Message = null);

    public sealed class InitializationResult
    {
        public IReadOnlyList<SourceState> Sources { get; init; } = Array.Empty<SourceState>();
        public bool Success => Sources.All(x => x.Status == SourceStatus.Ready || x.Status == SourceStatus.Disabled);
    }
}
