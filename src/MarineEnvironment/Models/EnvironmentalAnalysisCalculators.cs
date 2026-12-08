using System;

namespace MarineEnvironment.Models
{
    /// <summary>
    /// Project VGG seafloor-roughness classification used by the Python reference.
    /// </summary>
    public static class SeabedRoughnessCatalog
    {
        public const double FlatNormalCutoff = 8.9742;
        public const double NormalRoughCutoff = 14.3323;

        public static SeabedTerrain ClassifyVgg(double rawValue)
        {
            if (double.IsNaN(rawValue) || double.IsInfinity(rawValue))
                throw new ArgumentOutOfRangeException(nameof(rawValue), "VGG roughness must be finite.");
            if (rawValue > NormalRoughCutoff)
                return SeabedTerrain.Rough;
            if (rawValue > FlatNormalCutoff)
                return SeabedTerrain.Normal;
            return SeabedTerrain.Flat;
        }
    }

    /// <summary>
    /// Sound-speed approximation used by the Python reference SSP calculation.
    /// </summary>
    public static class SoundSpeedCalculator
    {
        public static double Calculate(double temperatureCelsius, double salinity, double depthMeters)
        {
            if (double.IsNaN(temperatureCelsius) || double.IsInfinity(temperatureCelsius))
                throw new ArgumentOutOfRangeException(nameof(temperatureCelsius));
            if (double.IsNaN(salinity) || double.IsInfinity(salinity))
                throw new ArgumentOutOfRangeException(nameof(salinity));
            if (double.IsNaN(depthMeters) || double.IsInfinity(depthMeters))
                throw new ArgumentOutOfRangeException(nameof(depthMeters));

            var t = temperatureCelsius;
            var z = Math.Abs(depthMeters);
            return 1449.2
                + (4.6 * t)
                - (0.055 * t * t)
                + (0.00029 * t * t * t)
                + ((1.34 - (0.01 * t)) * (salinity - 35.0))
                + (0.016 * z);
        }
    }
}
