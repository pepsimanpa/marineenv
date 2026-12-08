using System;
using System.Collections.Generic;

namespace MarineEnvironment.Models
{
    /// <summary>
    /// Requests representative environmental values for a rectangular operation area.
    /// Source ids are explicit so callers control which configured database/product is used.
    /// </summary>
    public sealed class AreaEnvironmentOverrides
    {
        public double? AverageDepthMeters { get; init; }

        /// <summary>Operator-entered representative current speed in m/s.</summary>
        public double? CurrentSpeedMetersPerSecond { get; init; }

        /// <summary>Operator-entered "toward" direction, clockwise from true north.</summary>
        public double? CurrentDirectionDegrees { get; init; }

        /// <summary>Operator-entered representative SSP. Empty means use the DB-calculated profile.</summary>
        public IReadOnlyList<SoundSpeedProfilePoint> MeanSoundSpeedProfile { get; init; }
            = Array.Empty<SoundSpeedProfilePoint>();
    }

    public sealed class AreaEnvironmentQuery
    {
        public double MinLatitude { get; init; }
        public double MaxLatitude { get; init; }
        public double MinLongitude { get; init; }
        public double MaxLongitude { get; init; }

        /// <summary>Custom raster width used for area statistics.</summary>
        public int Width { get; init; } = 120;

        /// <summary>Custom raster height used for area statistics.</summary>
        public int Height { get; init; } = 80;

        public DateTime? DateTime { get; init; }
        public SpatialSampling Sampling { get; init; } = SpatialSampling.Nearest;

        public string? BathymetrySourceId { get; init; }
        public string? CurrentSourceId { get; init; }

        /// <summary>Reserved for mean-SSP analysis.</summary>
        public string? TemperatureSourceId { get; init; }

        /// <summary>Reserved for mean-SSP analysis.</summary>
        public string? SalinitySourceId { get; init; }

        public AreaEnvironmentOverrides Overrides { get; init; } = new AreaEnvironmentOverrides();
    }

    /// <summary>
    /// Vector mean of all valid current cells in an operation-area raster.
    /// Direction is the oceanographic "toward" direction clockwise from true north.
    /// </summary>
    public sealed class AreaCurrentSummary
    {
        public string SourceId { get; init; } = string.Empty;
        public double EastwardVelocity { get; init; }
        public double NorthwardVelocity { get; init; }
        public double Speed { get; init; }
        public double Direction { get; init; }
        public int SampleCount { get; init; }
    }

    /// <summary>One depth/sound-speed sample in a representative mean SSP.</summary>
    public sealed record SoundSpeedProfilePoint(double DepthMeters, double SoundSpeedMetersPerSecond);

    /// <summary>
    /// Representative environmental values calculated over one rectangular operation area.
    /// </summary>
    public sealed class AreaEnvironmentResult
    {
        public double MinLatitude { get; init; }
        public double MaxLatitude { get; init; }
        public double MinLongitude { get; init; }
        public double MaxLongitude { get; init; }
        public DateTime? DateTime { get; init; }

        public string? BathymetrySourceId { get; init; }
        public double? DatabaseAverageDepthMeters { get; init; }
        public double? AverageDepthMeters { get; init; }
        public int BathymetrySampleCount { get; init; }
        public bool IsAverageDepthOverride { get; init; }

        public AreaCurrentSummary? DatabaseAverageCurrent { get; init; }
        public AreaCurrentSummary? AverageCurrent { get; init; }
        public bool IsAverageCurrentOverride { get; init; }

        public string? TemperatureSourceId { get; init; }
        public string? SalinitySourceId { get; init; }

        public IReadOnlyList<SoundSpeedProfilePoint> DatabaseMeanSoundSpeedProfile { get; init; }
            = Array.Empty<SoundSpeedProfilePoint>();

        /// <summary>Effective profile after operator override, when supplied.</summary>
        public IReadOnlyList<SoundSpeedProfilePoint> MeanSoundSpeedProfile { get; init; }
            = Array.Empty<SoundSpeedProfilePoint>();

        public bool IsMeanSoundSpeedProfileOverride { get; init; }
    }
}
