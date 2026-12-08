using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using MarineEnvironment.Models;

namespace MarineEnvironment.Viewer
{
    public partial class MainWindow
    {
        private readonly Dictionary<(int Row, int Column), SeabedGradeCellOverride> _seabedGradeCellOverrides
            = new Dictionary<(int Row, int Column), SeabedGradeCellOverride>();

        private AreaEnvironmentResult? _currentAreaEnvironmentResult;

        private sealed class SourceChoice
        {
            public SourceChoice(string label, string? sourceId)
            {
                Label = label;
                SourceId = sourceId;
            }

            public string Label { get; }
            public string? SourceId { get; }
        }

        private void RefreshAnalysisSources(IReadOnlyList<SourceState> sources)
        {
            SetSourceChoices(AreaBathymetrySourceComboBox, sources, EnvironmentType.Bathymetry);
            SetSourceChoices(AreaCurrentSourceComboBox, sources, EnvironmentType.Current);
            SetSourceChoices(AreaTemperatureSourceComboBox, sources, EnvironmentType.Temperature);
            SetSourceChoices(AreaSalinitySourceComboBox, sources, EnvironmentType.Salinity);
            SetSourceChoices(TerrainSourceComboBox, sources, EnvironmentType.SeabedRoughness);
        }

        private static void SetSourceChoices(
            ComboBox comboBox,
            IReadOnlyList<SourceState> sources,
            EnvironmentType type)
        {
            var items = new List<SourceChoice> { new SourceChoice("(None)", null) };
            items.AddRange(
                sources
                    .Where(x => x.Status == SourceStatus.Ready && x.Type == type)
                    .OrderBy(x => x.Id)
                    .Select(x => new SourceChoice(x.Id, x.Id)));

            comboBox.ItemsSource = items;
            comboBox.SelectedIndex = items.Count > 1 ? 1 : 0;
        }

        private static string? GetSelectedSourceId(ComboBox comboBox)
            => (comboBox.SelectedItem as SourceChoice)?.SourceId;

        private async void AnalyzeArea_Click(object sender, RoutedEventArgs e)
        {
            if (!TryReadSeabedGradeBounds(out var minLat, out var maxLat, out var minLon, out var maxLon))
            {
                MessageBox.Show(
                    this,
                    "Select an analysis area on the map, or enter valid Seabed Grade Min/Max coordinates first.");
                return;
            }

            if (!TryReadInt(AreaWidthTextBox, out var width)
                || !TryReadInt(AreaHeightTextBox, out var height)
                || width < 2 || height < 2)
            {
                MessageBox.Show(this, "Area analysis Width/Height must be integers of at least 2.");
                return;
            }

            AreaEnvironmentOverrides overrides;
            try
            {
                overrides = ReadAreaOverrides();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Area override input", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var query = new AreaEnvironmentQuery
            {
                MinLatitude = minLat,
                MaxLatitude = maxLat,
                MinLongitude = minLon,
                MaxLongitude = maxLon,
                Width = width,
                Height = height,
                DateTime = GetSelectedQueryDate(),
                BathymetrySourceId = GetSelectedSourceId(AreaBathymetrySourceComboBox),
                CurrentSourceId = GetSelectedSourceId(AreaCurrentSourceComboBox),
                TemperatureSourceId = GetSelectedSourceId(AreaTemperatureSourceComboBox),
                SalinitySourceId = GetSelectedSourceId(AreaSalinitySourceComboBox),
                Overrides = overrides
            };

            try
            {
                AnalyzeAreaButton.IsEnabled = false;
                Mouse.OverrideCursor = Cursors.Wait;
                var result = await Task.Run(() => _manager.AnalyzeArea(query));
                _currentAreaEnvironmentResult = result;
                AreaAnalysisResultTextBox.Text = FormatAreaEnvironmentResult(result);
                StatusText.Text =
                    $"Operation-area analysis complete. Depth samples {result.BathymetrySampleCount}, " +
                    $"SSP layers {result.MeanSoundSpeedProfile.Count}.";
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.ToString(), "Area analysis error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                Mouse.OverrideCursor = null;
                AnalyzeAreaButton.IsEnabled = true;
            }
        }

        private AreaEnvironmentOverrides ReadAreaOverrides()
        {
            double? depth = null;
            if (!string.IsNullOrWhiteSpace(AreaDepthOverrideTextBox.Text))
            {
                if (!TryReadDouble(AreaDepthOverrideTextBox, out var value))
                    throw new FormatException("Average depth override must be numeric or blank.");
                depth = value;
            }

            double? currentSpeed = null;
            double? currentDirection = null;
            var hasSpeed = !string.IsNullOrWhiteSpace(AreaCurrentSpeedOverrideTextBox.Text);
            var hasDirection = !string.IsNullOrWhiteSpace(AreaCurrentDirectionOverrideTextBox.Text);
            if (hasSpeed != hasDirection)
                throw new FormatException("Average current speed and direction overrides must be entered together.");

            if (hasSpeed)
            {
                if (!TryReadDouble(AreaCurrentSpeedOverrideTextBox, out var speed)
                    || !TryReadDouble(AreaCurrentDirectionOverrideTextBox, out var direction))
                {
                    throw new FormatException("Average current override values must be numeric.");
                }

                currentSpeed = speed;
                currentDirection = direction;
            }

            var ssp = ParseSspOverride(AreaSspOverrideTextBox.Text);
            return new AreaEnvironmentOverrides
            {
                AverageDepthMeters = depth,
                CurrentSpeedMetersPerSecond = currentSpeed,
                CurrentDirectionDegrees = currentDirection,
                MeanSoundSpeedProfile = ssp
            };
        }

        private static IReadOnlyList<SoundSpeedProfilePoint> ParseSspOverride(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return Array.Empty<SoundSpeedProfilePoint>();

            var result = new List<SoundSpeedProfilePoint>();
            var lines = text.Replace("\r", string.Empty)
                .Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var rawLine in lines)
            {
                var line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal))
                    continue;

                var parts = line.Split(new[] { ',', ';', '\t', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length != 2
                    || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var depth)
                    || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var speed))
                {
                    throw new FormatException(
                        $"Invalid SSP override line '{rawLine}'. Use one 'depth,soundSpeed' pair per line.");
                }

                result.Add(new SoundSpeedProfilePoint(depth, speed));
            }

            return result;
        }

        private void ResetAreaOverrides_Click(object sender, RoutedEventArgs e)
        {
            AreaDepthOverrideTextBox.Clear();
            AreaCurrentSpeedOverrideTextBox.Clear();
            AreaCurrentDirectionOverrideTextBox.Clear();
            AreaSspOverrideTextBox.Clear();
            StatusText.Text = "Area environment overrides cleared. Next analysis will use DB-calculated values.";
        }

        private static string FormatAreaEnvironmentResult(AreaEnvironmentResult result)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"Area: Lat {result.MinLatitude:0.#####}..{result.MaxLatitude:0.#####}, " +
                          $"Lon {result.MinLongitude:0.#####}..{result.MaxLongitude:0.#####}");

            sb.AppendLine($"Average depth DB: {FormatNullable(result.DatabaseAverageDepthMeters, "0.0", "m")}");
            sb.AppendLine($"Average depth effective: {FormatNullable(result.AverageDepthMeters, "0.0", "m")}" +
                          (result.IsAverageDepthOverride ? "  [override]" : string.Empty));

            sb.AppendLine("Average current DB: " + FormatCurrent(result.DatabaseAverageCurrent));
            sb.AppendLine("Average current effective: " + FormatCurrent(result.AverageCurrent) +
                          (result.IsAverageCurrentOverride ? "  [override]" : string.Empty));

            sb.AppendLine($"Mean SSP DB: {result.DatabaseMeanSoundSpeedProfile.Count} layer(s)");
            sb.AppendLine($"Mean SSP effective: {result.MeanSoundSpeedProfile.Count} layer(s)" +
                          (result.IsMeanSoundSpeedProfileOverride ? "  [override]" : string.Empty));

            foreach (var point in result.MeanSoundSpeedProfile)
                sb.AppendLine($"  {point.DepthMeters,7:0.0} m  {point.SoundSpeedMetersPerSecond,8:0.00} m/s");

            return sb.ToString();
        }

        private static string FormatNullable(double? value, string format, string unit)
            => value.HasValue
                ? value.Value.ToString(format, CultureInfo.InvariantCulture) + " " + unit
                : "-";

        private static string FormatCurrent(AreaCurrentSummary? current)
            => current == null
                ? "-"
                : string.Format(
                    CultureInfo.InvariantCulture,
                    "{0:0.000} m/s @ {1:0.0}° (U {2:0.000}, V {3:0.000}, n={4}, {5})",
                    current.Speed,
                    current.Direction,
                    current.EastwardVelocity,
                    current.NorthwardVelocity,
                    current.SampleCount,
                    current.SourceId);

        private void AddOrUpdateSeabedOverride_Click(object sender, RoutedEventArgs e)
        {
            if (!TryReadInt(OverrideRowTextBox, out var row)
                || !TryReadInt(OverrideColumnTextBox, out var column)
                || row < 0 || column < 0)
            {
                MessageBox.Show(this, "Override Row/Column must be zero-based non-negative integers.");
                return;
            }

            int? density = OverrideDensityComboBox.SelectedIndex <= 0
                ? (int?)null
                : OverrideDensityComboBox.SelectedIndex;

            SeabedTerrain? terrain = OverrideTerrainComboBox.SelectedIndex switch
            {
                1 => SeabedTerrain.Flat,
                2 => SeabedTerrain.Normal,
                3 => SeabedTerrain.Rough,
                _ => (SeabedTerrain?)null
            };

            OperationalSeabedMaterial? material = OverrideSeabedComboBox.SelectedIndex <= 0
                ? (OperationalSeabedMaterial?)null
                : (OperationalSeabedMaterial)OverrideSeabedComboBox.SelectedIndex;

            var key = (row, column);
            if (!density.HasValue && !terrain.HasValue && !material.HasValue)
            {
                _seabedGradeCellOverrides.Remove(key);
            }
            else
            {
                _seabedGradeCellOverrides[key] = new SeabedGradeCellOverride
                {
                    Row = row,
                    Column = column,
                    ContactDensity = density,
                    Terrain = terrain,
                    SeabedMaterial = material
                };
            }

            RefreshSeabedOverrideStatus();
        }

        private void ClearSeabedOverrides_Click(object sender, RoutedEventArgs e)
        {
            ClearSeabedGradeOverrides();
            StatusText.Text = "Seabed-grade cell overrides cleared.";
        }

        private void ClearSeabedGradeOverrides()
        {
            _seabedGradeCellOverrides.Clear();
            RefreshSeabedOverrideStatus();
        }

        private void RefreshSeabedOverrideStatus()
        {
            if (SeabedOverrideStatusText == null)
                return;

            if (_seabedGradeCellOverrides.Count == 0)
            {
                SeabedOverrideStatusText.Text = "Cell overrides: none";
                return;
            }

            var preview = string.Join(
                ", ",
                _seabedGradeCellOverrides.Keys
                    .OrderBy(x => x.Row)
                    .ThenBy(x => x.Column)
                    .Take(8)
                    .Select(x => $"({x.Row},{x.Column})"));
            if (_seabedGradeCellOverrides.Count > 8)
                preview += ", ...";

            SeabedOverrideStatusText.Text =
                $"Cell overrides: {_seabedGradeCellOverrides.Count}  {preview}";
        }
    }
}
