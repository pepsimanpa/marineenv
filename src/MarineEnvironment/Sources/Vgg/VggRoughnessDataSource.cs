using System;
using System.Collections.Generic;
using System.Linq;
using MarineEnvironment.Configuration;
using MarineEnvironment.Models;
using MarineEnvironment.Sources.NetCdf;

namespace MarineEnvironment.Sources.Vgg
{
    /// <summary>
    /// VGG seafloor-roughness classifier used by the project seabed-grade model.
    /// The source NetCDF/GMT grid is sampled through the generic NetCDF reader and
    /// converted to the same three terrain classes used by the Python reference:
    /// Flat <= 8.9742, Normal <= 14.3323, Rough > 14.3323.
    /// </summary>
    internal sealed class VggRoughnessDataSource : IEnvironmentDataSource
    {
        public const double FlatNormalCutoff = 8.9742;
        public const double NormalRoughCutoff = 14.3323;

        private readonly NetCdfDataSource _inner;

        public VggRoughnessDataSource(DataSourceOption option, string resolvedPath)
        {
            _inner = new NetCdfDataSource(option, resolvedPath);
        }

        public string Id => _inner.Id;
        public EnvironmentType Type => EnvironmentType.SeabedRoughness;
        public SourceStatus Status => _inner.Status;
        public string? StatusMessage => _inner.StatusMessage;

        public EnvironmentValue? Query(EnvironmentQuery query)
        {
            var raw = _inner.Query(query);
            if (raw == null || !TryToFiniteDouble(raw.Value, out var rawValue))
                return null;

            var terrain = Classify(rawValue);
            var metadata = CopyMetadata(raw.Metadata);
            AddClassificationMetadata(metadata, rawValue);

            return new EnvironmentValue(
                Id,
                EnvironmentType.SeabedRoughness,
                terrain,
                null,
                raw.Latitude,
                raw.Longitude,
                raw.Depth,
                raw.DateTime,
                "VGG terrain class",
                metadata);
        }

        public GridResult QueryGrid(GridQuery query)
        {
            var raw = _inner.QueryGrid(query);
            var values = new double?[raw.Values.Length];
            var labels = new string?[raw.Values.Length];
            double? minimum = null;
            double? maximum = null;

            for (var i = 0; i < raw.Values.Length; i++)
            {
                var rawValue = raw.Values[i];
                if (!rawValue.HasValue || double.IsNaN(rawValue.Value) || double.IsInfinity(rawValue.Value))
                    continue;

                var terrain = Classify(rawValue.Value);
                var numeric = ToNumeric(terrain);
                values[i] = numeric;
                labels[i] = terrain.ToString();
                minimum = !minimum.HasValue ? numeric : Math.Min(minimum.Value, numeric);
                maximum = !maximum.HasValue ? numeric : Math.Max(maximum.Value, numeric);
            }

            var metadata = CopyMetadata(raw.Metadata);
            metadata["classificationScheme"] = "VGG_SEABED_ROUGHNESS_V1";
            metadata["rawVariable"] = raw.Variable ?? "z";
            metadata["flatNormalCutoff"] = FlatNormalCutoff;
            metadata["normalRoughCutoff"] = NormalRoughCutoff;
            metadata["classes"] = "1=Flat,2=Normal,3=Rough";

            return new GridResult
            {
                SourceId = Id,
                Type = EnvironmentType.SeabedRoughness,
                Width = raw.Width,
                Height = raw.Height,
                Latitudes = raw.Latitudes,
                Longitudes = raw.Longitudes,
                Values = values,
                Labels = labels,
                Unit = null,
                DateTime = raw.DateTime,
                Variable = "VGG terrain class",
                Minimum = minimum,
                Maximum = maximum,
                Metadata = metadata
            };
        }

        public void Dispose() => _inner.Dispose();

        public static SeabedTerrain Classify(double rawValue)
        {
            if (rawValue > NormalRoughCutoff)
                return SeabedTerrain.Rough;
            if (rawValue > FlatNormalCutoff)
                return SeabedTerrain.Normal;
            return SeabedTerrain.Flat;
        }

        private static double ToNumeric(SeabedTerrain terrain)
        {
            switch (terrain)
            {
                case SeabedTerrain.Flat: return 1.0;
                case SeabedTerrain.Normal: return 2.0;
                case SeabedTerrain.Rough: return 3.0;
                default: throw new ArgumentOutOfRangeException(nameof(terrain));
            }
        }

        private static bool TryToFiniteDouble(object? value, out double result)
        {
            try
            {
                result = Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture);
                return !double.IsNaN(result) && !double.IsInfinity(result);
            }
            catch
            {
                result = 0.0;
                return false;
            }
        }

        private static Dictionary<string, object?> CopyMetadata(IReadOnlyDictionary<string, object?>? metadata)
        {
            return metadata == null
                ? new Dictionary<string, object?>()
                : metadata.ToDictionary(x => x.Key, x => x.Value);
        }

        private static void AddClassificationMetadata(Dictionary<string, object?> metadata, double rawValue)
        {
            metadata["classificationScheme"] = "VGG_SEABED_ROUGHNESS_V1";
            metadata["rawValue"] = rawValue;
            metadata["flatNormalCutoff"] = FlatNormalCutoff;
            metadata["normalRoughCutoff"] = NormalRoughCutoff;
        }
    }
}
