using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using MarineEnvironment;
using MarineEnvironment.Configuration;
using MarineEnvironment.Models;

namespace KoreaSedimentSmoke
{
    internal static class Program
    {
        private static readonly (string Code, string Name, double? Mud, double? Sand, double Burial)[] Expected =
        {
            ("R", "Rocky Bottom", null, null, 0),
            ("G", "Gravel", null, null, 0),
            ("sG", "Sandy Gravel", null, null, 0),
            ("msG", "Muddy Sandy Gravel", null, null, 0),
            ("mG", "Muddy Gravel", null, null, 0),
            ("S", "Sand", 50, 50, 5),
            ("(g)S", "Slightly Gravelly Sand", 50, 50, 5),
            ("gS", "Gravelly Sand", null, null, 0),
            ("cS", "Clayey Sand", 50, 50, 5),
            ("zS", "Silty Sand", 50, 50, 5),
            ("mS", "Muddy Sand", 70, 30, 35),
            ("(g)mS", "Slightly Gravelly Muddy Sand", 70, 30, 15),
            ("gmS", "Gravelly Muddy Sand", null, null, 0),
            ("sM", "Sandy Mud", 80, 20, 65),
            ("(g)sM", "Slightly Gravelly Sandy Mud", 80, 20, 65),
            ("sZ", "Sandy Silt", 50, 50, 5),
            ("gM", "Gravelly Mud", null, null, 0),
            ("(g)M", "Slightly Gravelly Mud", null, null, 0),
            ("Z", "Silt", 50, 50, 5),
            ("M", "Mud", 100, 0, 85),
            ("sC", "Sandy Clay", 50, 50, 5),
            ("C", "Clay", 50, 50, 5)
        };

        public static void Main()
        {
            var dir = Path.Combine(Path.GetTempPath(), "marineenv-korea-smoke-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                CheckCatalog();
                CheckPythonReferenceCalculators();
                var locations = Enumerable.Range(0, Expected.Length)
                    .Select(i => (X: 124.0 + (i % 11) * 0.2,
                                  Y: 33.0 + (i / 11) * 0.2))
                    .ToArray();
                var koreaPath = Path.Combine(dir, "korea_sediment_deposits_type");
                WriteShapefile(koreaPath, "deposit", Expected.Select(x => x.Code).ToArray(), locations);

                using var manager = new MarineEnvironmentManager();
                var koreaState = manager.LoadSource(new DataSourceOption
                {
                    Id = "KOREA_SMOKE",
                    Type = EnvironmentType.Seabed,
                    Format = DataSourceFormat.KoreaSediment,
                    Path = koreaPath + ".shp",
                    Priority = 10
                });
                Check(koreaState.Status == SourceStatus.Ready,
                    "Domestic source initialization: " + koreaState.Message);

                for (var i = 0; i < Expected.Length; i++)
                {
                    var expected = Expected[i];
                    var p = locations[i];
                    var query = new EnvironmentQuery
                    {
                        Longitude = p.X + 0.05,
                        Latitude = p.Y + 0.05
                    };
                    var result = manager.QuerySource("KOREA_SMOKE", query);
                    var raw = result.SourceValue?.Value as KoreaSedimentValue;
                    Check(raw != null, "Missing domestic polygon " + expected.Code);
                    Check(raw!.Code == expected.Code, "Wrong code for " + expected.Code);
                    Check(raw.OriginalClassification == expected.Name,
                        "Wrong original classification for " + expected.Code);
                    Check(result.DerivedValues.Count == 1,
                        "Expected ONE Korean derived result for " + expected.Code);
                    var derived = result.DerivedValues[0].Value as KoreaSedimentDerivedValue;
                    Check(derived != null, "Wrong derived type for " + expected.Code);
                    Equal(expected.Mud, derived!.MudPercent, expected.Code + " mud");
                    Equal(expected.Sand, derived.SandPercent, expected.Code + " sand");
                    Equal(expected.Burial, derived.BurialRatePercent, expected.Code + " burial");
                    Check(result.SourceValue!.Metadata!["depositCode"].ToString() == expected.Code,
                        "Original code metadata mismatch " + expected.Code);
                }

                // Distinguish case-sensitive Python operational codes mS (70/30B) and sM (80/20).
                Check(KoreaSedimentCatalog.TryGet("mS", out var mS) && mS.BurialRatePercent == 35,
                    "mS code case sensitivity");
                Check(KoreaSedimentCatalog.TryGet("sM", out var sM) && sM.BurialRatePercent == 65,
                    "sM code case sensitivity");
                Check(!KoreaSedimentCatalog.TryGet("ms", out _),
                    "Do not match non-existent ambiguous lowercase code");

                var grid = manager.QueryGrid("KOREA_SMOKE", new GridQuery
                {
                    MinLatitude = 33.02,
                    MaxLatitude = 33.08,
                    MinLongitude = 124.02,
                    MaxLongitude = 124.08,
                    Width = 2,
                    Height = 2
                });
                Check(grid.Values.All(x => x == 1), "Grid should return domestic R index, not a SHOM index");
                Check(grid.Labels!.All(x => x != null && x.Contains("Rocky Bottom") && x.Contains("burial 0%")),
                    "Grid raw/derived labels not exposed");
                Check(grid.Metadata!["classificationScheme"].ToString() == "KoreaDeposit",
                    "Viewer must distinguish domestic grid from SHOM");

                var missing = manager.QuerySource("KOREA_SMOKE",
                    new EnvironmentQuery { Latitude = 33.15, Longitude = 123.50 }).SourceValue;
                Check(missing == null, "No polygon should mean no domestic data, not global fallback");

                // Two independent sources at one coordinate: Python mS = Sedi_BR_Idx 3,
                // represented as 70/30(B), 35%; SHOM rock, 0%. Neither result overrides the other.
                const int overlapIndex = 10; // mS
                var overlap = locations[overlapIndex];
                var shomPath = Path.Combine(dir, "mock_shom");
                var shomFallback = (X: 130.0, Y: 37.0);
                WriteShapefile(shomPath, "typelem", new[] { "NFRoche", "NFRoche" }, new[] { overlap, shomFallback });
                var shomMappingPath = Path.Combine(dir, "shom-mapping.json");
                File.WriteAllText(shomMappingPath,
                    "{\"id\":\"SMOKE_SHOM\",\"rules\":[{\"shomCodes\":[\"NFRoche\"],"
                    + "\"shomOriginalClassification\":\"Rock\",\"primaryClassification\":\"암반\","
                    + "\"seabed\":\"암반\",\"burialRatePercent\":0}]}");
                var shomState = manager.LoadSource(new DataSourceOption
                {
                    Id = "SHOM_SMOKE",
                    Type = EnvironmentType.Seabed,
                    Format = DataSourceFormat.ShomSeabed,
                    Path = shomPath + ".shp",
                    SeabedMappingPath = shomMappingPath,
                    Priority = 20
                });
                Check(shomState.Status == SourceStatus.Ready,
                    "SHOM mock source initialization: " + shomState.Message);
                var both = manager.Query(new EnvironmentQuery
                {
                    Longitude = overlap.X + 0.05,
                    Latitude = overlap.Y + 0.05
                });
                Check(both.SourceValues.Count(x => x.Type == EnvironmentType.Seabed) == 2,
                    "Expected two INDEPENDENT original seabed values");
                Check(both.SourceValues.Any(x => x.Value is KoreaSedimentValue k && k.Code == "mS"),
                    "Korea raw mS missing");
                Check(both.SourceValues.Any(x => x.Value is SeabedValue s && s.Code == "NFRoche"),
                    "SHOM raw NFRoche missing");
                Check(both.DerivedValues.Any(x => x.SourceId == "KOREA_SMOKE"
                    && x.Value is KoreaSedimentDerivedValue k && k.BurialRatePercent == 35),
                    "Domestic burial mapping missing or overridden");
                Check(both.DerivedValues.Any(x => x.SourceId == "SHOM_SMOKE"
                    && x.Value is SeabedDerivedValue s && s.BurialRatePercent == 0),
                    "Existing SHOM burial mapping missing or overridden");

                // Seabed-grade API: Korean layer wins where both sources exist.
                var gradeOverlap = manager.QuerySeabedGradeGrid(new SeabedGradeGridQuery
                {
                    MinLatitude = overlap.Y + 0.04,
                    MaxLatitude = overlap.Y + 0.06,
                    MinLongitude = overlap.X + 0.04,
                    MaxLongitude = overlap.X + 0.06,
                    Columns = 1,
                    Rows = 1
                }).GetCell(0, 0);
                Check(gradeOverlap.SourceId == "KOREA_SMOKE",
                    "Priority fallback should prefer Korean sediment over SHOM.");
                Check(gradeOverlap.SourcePriority == 10, "Korean grade priority should be 10.");
                Check(gradeOverlap.Grade == "B1", "Python mS (Idx 3) + Flat + density 1 should be B1.");

                // User inputs apply uniformly to the analysis cells.
                var gradeRough = manager.QuerySeabedGradeGrid(new SeabedGradeGridQuery
                {
                    MinLatitude = overlap.Y + 0.04,
                    MaxLatitude = overlap.Y + 0.06,
                    MinLongitude = overlap.X + 0.04,
                    MaxLongitude = overlap.X + 0.06,
                    Columns = 1,
                    Rows = 1,
                    ContactDensity = 3,
                    Terrain = SeabedTerrain.Rough
                }).GetCell(0, 0);
                Check(gradeRough.Grade == "C3", "Python mS (Idx 3) + Rough + density 3 should be C3.");

                var gradeOverride = manager.QuerySeabedGradeGrid(new SeabedGradeGridQuery
                {
                    MinLatitude = overlap.Y + 0.04,
                    MaxLatitude = overlap.Y + 0.06,
                    MinLongitude = overlap.X + 0.04,
                    MaxLongitude = overlap.X + 0.06,
                    Columns = 1,
                    Rows = 1,
                    CellOverrides = new[]
                    {
                        new SeabedGradeCellOverride
                        {
                            Row = 0,
                            Column = 0,
                            ContactDensity = 2,
                            Terrain = SeabedTerrain.Normal,
                            SeabedMaterial = OperationalSeabedMaterial.Mud100
                        }
                    }
                }).GetCell(0, 0);
                Check(gradeOverride.Grade == "D2",
                    "Python Idx 5 + Normal + density 2 override should be D2.");
                Check(gradeOverride.SourceId == "OPERATOR_OVERRIDE"
                    && gradeOverride.IsContactDensityOverride
                    && gradeOverride.IsTerrainOverride
                    && gradeOverride.IsSeabedOverride,
                    "Cell override provenance flags are incomplete.");

                // Outside domestic coverage, SHOM is used as the lower-priority fallback.
                var gradeFallback = manager.QuerySeabedGradeGrid(new SeabedGradeGridQuery
                {
                    MinLatitude = shomFallback.Y + 0.04,
                    MaxLatitude = shomFallback.Y + 0.06,
                    MinLongitude = shomFallback.X + 0.04,
                    MaxLongitude = shomFallback.X + 0.06,
                    Columns = 1,
                    Rows = 1
                }).GetCell(0, 0);
                Check(gradeFallback.SourceId == "SHOM_SMOKE",
                    "SHOM should be used when the Korean layer has no polygon.");
                Check(gradeFallback.SourcePriority == 20, "SHOM grade priority should be 20.");
                Check(gradeFallback.Grade == "B1", "Flat + density 1 + rock should be B1.");

                // Regression guard: the repository SHOM operational mapping must also start
                // non-rock sediment at 50/50. NFS must never return the removed 0/100 class.
                var shomSandOrigin = (X: 131.0, Y: 38.0);
                var shomSandPath = Path.Combine(dir, "mock_shom_sand");
                WriteShapefile(shomSandPath, "typelem", new[] { "NFS" }, new[] { shomSandOrigin });
                var repositoryShomMapping = FindRepositoryFile(
                    "config", "shom.seabed.mapping.json");
                var shomSandState = manager.LoadSource(new DataSourceOption
                {
                    Id = "SHOM_SAND_SMOKE",
                    Type = EnvironmentType.Seabed,
                    Format = DataSourceFormat.ShomSeabed,
                    Path = shomSandPath + ".shp",
                    SeabedMappingPath = repositoryShomMapping,
                    Priority = 20
                });
                Check(shomSandState.Status == SourceStatus.Ready,
                    "SHOM sand source initialization: " + shomSandState.Message);
                var shomSandResult = manager.QuerySource("SHOM_SAND_SMOKE",
                    new EnvironmentQuery
                    {
                        Longitude = shomSandOrigin.X + 0.05,
                        Latitude = shomSandOrigin.Y + 0.05
                    });
                var shomSandDerived = shomSandResult.DerivedValues
                    .Select(x => x.Value).OfType<SeabedDerivedValue>().SingleOrDefault();
                Check(shomSandDerived != null, "NFS example mapping must produce a derived value.");
                Equal(50, shomSandDerived!.MudPercent, "NFS example mapping mud");
                Equal(50, shomSandDerived.SandPercent, "NFS example mapping sand");
                Equal(5, shomSandDerived.BurialRatePercent, "NFS example mapping burial");

                var shomSandGrade = manager.QuerySeabedGradeGrid(new SeabedGradeGridQuery
                {
                    MinLatitude = shomSandOrigin.Y + 0.04,
                    MaxLatitude = shomSandOrigin.Y + 0.06,
                    MinLongitude = shomSandOrigin.X + 0.04,
                    MaxLongitude = shomSandOrigin.X + 0.06,
                    Columns = 1,
                    Rows = 1
                }).GetCell(0, 0);
                Check(shomSandGrade.SourceId == "SHOM_SAND_SMOKE",
                    "NFS grade cell should use the SHOM sand source.");
                Check(shomSandGrade.Grade == "A1",
                    "NFS 50/50 + Flat + density 1 should produce A1, not NoData.");

                // Representative SHOM codes must match Python SEDI_IDX_GLOBAL.
                var shomRefPath = Path.Combine(dir, "mock_shom_python_reference");
                var shomRefOrigins = new[]
                {
                    (X: 132.0, Y: 39.0),
                    (X: 132.2, Y: 39.0),
                    (X: 132.4, Y: 39.0),
                    (X: 132.6, Y: 39.0),
                    (X: 132.8, Y: 39.0),
                    (X: 133.0, Y: 39.0),
                    (X: 133.2, Y: 39.0)
                };
                WriteShapefile(
                    shomRefPath,
                    "typelem",
                    new[] { "NFSGV", "NFVC", "NFSiA", "NFSA", "NFNoP", "NFCo", "NFSGVg" },
                    shomRefOrigins);
                var shomRefState = manager.LoadSource(new DataSourceOption
                {
                    Id = "SHOM_PYTHON_REFERENCE",
                    Type = EnvironmentType.Seabed,
                    Format = DataSourceFormat.ShomSeabed,
                    Path = shomRefPath + ".shp",
                    SeabedMappingPath = repositoryShomMapping,
                    Priority = 20
                });
                Check(shomRefState.Status == SourceStatus.Ready,
                    "SHOM Python-reference source initialization: " + shomRefState.Message);

                CheckShomDerived(manager, "SHOM_PYTHON_REFERENCE", shomRefOrigins[0], 70, 30, 15, "NFSGV / Idx2");
                CheckShomDerived(manager, "SHOM_PYTHON_REFERENCE", shomRefOrigins[1], 70, 30, 35, "NFVC / Idx3");
                CheckShomDerived(manager, "SHOM_PYTHON_REFERENCE", shomRefOrigins[2], 80, 20, 65, "NFSiA / Idx4");
                CheckShomDerived(manager, "SHOM_PYTHON_REFERENCE", shomRefOrigins[3], 100, 0, 85, "NFSA / Idx5");
                var hard = manager.QuerySource("SHOM_PYTHON_REFERENCE", new EnvironmentQuery
                {
                    Longitude = shomRefOrigins[4].X + 0.05,
                    Latitude = shomRefOrigins[4].Y + 0.05
                });
                var hardDerived = hard.DerivedValues.Select(x => x.Value).OfType<SeabedDerivedValue>().SingleOrDefault();
                Check(hardDerived != null && hardDerived.Seabed == "암반",
                    "NFNoP must map to Python hard-bottom Idx6.");

                var nfco = manager.QuerySource("SHOM_PYTHON_REFERENCE", new EnvironmentQuery
                {
                    Longitude = shomRefOrigins[5].X + 0.05,
                    Latitude = shomRefOrigins[5].Y + 0.05
                });
                Check(nfco.SourceValue != null && nfco.DerivedValues.Count == 0,
                    "NFCo is not present in Python SEDI_IDX_GLOBAL and must remain unmapped.");
                CheckShomDerived(manager, "SHOM_PYTHON_REFERENCE", shomRefOrigins[6], 70, 30, 35, "NFSGVg / Idx3");

                // Cell-size mode resolves dimensions inside the DLL.
                var cellSizeGrid = manager.QuerySeabedGradeGrid(new SeabedGradeGridQuery
                {
                    MinLatitude = overlap.Y + 0.01,
                    MaxLatitude = overlap.Y + 0.09,
                    MinLongitude = overlap.X + 0.01,
                    MaxLongitude = overlap.X + 0.09,
                    GridMode = SeabedGradeGridMode.CellSizeKilometers,
                    CellSizeKilometers = 100
                });
                Check(cellSizeGrid.Columns == 1 && cellSizeGrid.Rows == 1,
                    "Large requested cell size should produce one analysis cell.");

                var projected = Path.Combine(dir, "invalid-crs");
                WriteShapefile(projected, "deposit", new[] { "R" }, new[] { (125.0, 34.0) });
                File.WriteAllText(projected + ".prj", "PROJCS[\"Test projected dataset\"]");
                var invalid = manager.LoadSource(new DataSourceOption
                {
                    Id = "INVALID_CRS",
                    Type = EnvironmentType.Seabed,
                    Format = DataSourceFormat.KoreaSediment,
                    Path = projected + ".shp"
                });
                Check(invalid.Status != SourceStatus.Ready,
                    "Projected coordinates must not be silently interpreted as WGS84");

                Console.WriteLine("PASS: Python-aligned Korea/SHOM sediment mapping, VGG/SSP calculators, grade table, cell overrides, fallback, no-data and CRS rejection.");
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        private static void CheckShomDerived(
            MarineEnvironmentManager manager,
            string sourceId,
            (double X, double Y) origin,
            double mud,
            double sand,
            double burial,
            string label)
        {
            var result = manager.QuerySource(sourceId, new EnvironmentQuery
            {
                Longitude = origin.X + 0.05,
                Latitude = origin.Y + 0.05
            });
            var derived = result.DerivedValues.Select(x => x.Value).OfType<SeabedDerivedValue>().SingleOrDefault();
            Check(derived != null, label + " mapping missing.");
            Equal(mud, derived!.MudPercent, label + " mud");
            Equal(sand, derived.SandPercent, label + " sand");
            Equal(burial, derived.BurialRatePercent, label + " burial");
        }

        private static void CheckPythonReferenceCalculators()
        {
            // marine_query.py: VGG_CUTOFF1=8.9742, VGG_CUTOFF2=14.3323.
            Check(SeabedRoughnessCatalog.ClassifyVgg(8.9742) == SeabedTerrain.Flat,
                "VGG cutoff1 itself must remain Flat.");
            Check(SeabedRoughnessCatalog.ClassifyVgg(8.9742001) == SeabedTerrain.Normal,
                "VGG value above cutoff1 must be Normal.");
            Check(SeabedRoughnessCatalog.ClassifyVgg(14.3323) == SeabedTerrain.Normal,
                "VGG cutoff2 itself must remain Normal.");
            Check(SeabedRoughnessCatalog.ClassifyVgg(14.3323001) == SeabedTerrain.Rough,
                "VGG value above cutoff2 must be Rough.");

            // Python reference formula at T=10 C, S=35, Z=100 m => 1491.59 m/s.
            Equal(1491.59, SoundSpeedCalculator.Calculate(10, 35, 100), "Python SSP sound-speed formula");

            // Python SEDI_GRADE_TABLE:
            // Flat   [A,B,B,C,D,B]
            // Normal [B,B,C,C,D,C]
            // Rough  [C,C,C,C,D,C]
            var expectedLetters = new[,]
            {
                { 'A', 'B', 'B', 'C', 'D', 'B' },
                { 'B', 'B', 'C', 'C', 'D', 'C' },
                { 'C', 'C', 'C', 'C', 'D', 'C' }
            };
            var terrains = new[] { SeabedTerrain.Flat, SeabedTerrain.Normal, SeabedTerrain.Rough };
            for (var terrainIndex = 0; terrainIndex < terrains.Length; terrainIndex++)
            {
                for (var materialIndex = 1; materialIndex <= 6; materialIndex++)
                {
                    var material = (OperationalSeabedMaterial)materialIndex;
                    Check(SeabedGradeCatalog.TryResolveMaterial(
                        material, out var seabed, out var mud, out var sand, out var burial, out _),
                        "Operational material preset missing: " + material);

                    for (var density = 1; density <= 3; density++)
                    {
                        Check(SeabedGradeCatalog.TryCalculate(
                            seabed, mud, sand, burial, terrains[terrainIndex], density,
                            out var grade, out _, out _),
                            "Grade calculation failed for " + material);
                        var expected = expectedLetters[terrainIndex, materialIndex - 1].ToString()
                            + density.ToString(System.Globalization.CultureInfo.InvariantCulture);
                        Check(grade == expected,
                            $"Python grade table mismatch: {material}/{terrains[terrainIndex]}/D{density}, expected {expected}, got {grade}");
                    }
                }
            }
        }

        private static void CheckCatalog()
        {
            Check(KoreaSedimentCatalog.All.Count == Expected.Length, "Expected 22 deposit codes");
            Check(!KoreaSedimentCatalog.All.Any(x => x.MudPercent == 0 && x.SandPercent == 100),
                "Domestic operational mapping must not emit the removed 0/100 sand class.");
            foreach (var e in Expected)
            {
                Check(KoreaSedimentCatalog.TryGet(e.Code, out var d), "Catalog missing " + e.Code);
                Check(d.OriginalClassification == e.Name, "Catalog original classification " + e.Code);
                Equal(e.Mud, d.MudPercent, e.Code + " catalog mud");
                Equal(e.Sand, d.SandPercent, e.Code + " catalog sand");
                Equal(e.Burial, d.BurialRatePercent, e.Code + " catalog burial");
            }
        }

        private static string FindRepositoryFile(params string[] parts)
        {
            var roots = new[]
            {
                Environment.CurrentDirectory,
                AppContext.BaseDirectory
            };

            foreach (var initialRoot in roots)
            {
                var directory = new DirectoryInfo(initialRoot);
                for (var i = 0; directory != null && i < 10; i++, directory = directory.Parent)
                {
                    var candidate = parts.Aggregate(directory.FullName, Path.Combine);
                    if (File.Exists(candidate))
                        return candidate;
                }
            }

            throw new FileNotFoundException(
                "Repository file not found: " + Path.Combine(parts));
        }

        private static void WriteShapefile(string path, string field, string[] codes,
            (double X, double Y)[] origins)
        {
            if (codes.Length != origins.Length)
                throw new ArgumentException("Codes and square origins mismatch.");

            // A minimal but valid Polygon shapefile, index and ASCII-code DBF;
            // no production Korean or SHOM data is uploaded to the repository.
            const int recordBytes = 128; // Polygon content for one five-vertex ring
            var bbox = (MinX: origins.Min(p => p.X), MinY: origins.Min(p => p.Y),
                MaxX: origins.Max(p => p.X + 0.1), MaxY: origins.Max(p => p.Y + 0.1));

            using (var file = File.Create(path + ".shp"))
            using (var w = new BinaryWriter(file))
            {
                WriteHeader(w, (100 + codes.Length * (8 + recordBytes)) / 2, bbox);
                for (var i = 0; i < codes.Length; i++)
                {
                    WriteBigInt32(w, i + 1);
                    WriteBigInt32(w, recordBytes / 2);
                    w.Write(5); // Polygon
                    var x = origins[i].X;
                    var y = origins[i].Y;
                    w.Write(x);
                    w.Write(y);
                    w.Write(x + 0.1);
                    w.Write(y + 0.1);
                    w.Write(1); // Number of parts
                    w.Write(5); // Five points, closed square
                    w.Write(0); // Part start index
                    foreach (var point in new[]
                    {
                        (X:x, Y:y), (X:x, Y:y + 0.1), (X:x + 0.1, Y:y + 0.1),
                        (X:x + 0.1, Y:y), (X:x, Y:y)
                    })
                    {
                        w.Write(point.X);
                        w.Write(point.Y);
                    }
                }
            }

            using (var file = File.Create(path + ".shx"))
            using (var w = new BinaryWriter(file))
            {
                WriteHeader(w, (100 + codes.Length * 8) / 2, bbox);
                var offsetWords = 50;
                for (var i = 0; i < codes.Length; i++)
                {
                    WriteBigInt32(w, offsetWords);
                    WriteBigInt32(w, recordBytes / 2);
                    offsetWords += 4 + recordBytes / 2;
                }
            }

            using (var file = File.Create(path + ".dbf"))
            using (var w = new BinaryWriter(file))
            {
                w.Write((byte)3);
                w.Write((byte)126); // 2026 - 1900
                w.Write((byte)10);
                w.Write((byte)2);
                w.Write(codes.Length);
                w.Write((ushort)65); // DBF 32-byte header + 32-byte field + terminator
                w.Write((ushort)81); // Deletion flag + 80-byte classification code
                w.Write(new byte[20]);
                var descriptor = new byte[32];
                Encoding.ASCII.GetBytes(field).CopyTo(descriptor, 0);
                descriptor[11] = (byte)'C';
                descriptor[16] = 80;
                w.Write(descriptor);
                w.Write((byte)0x0D);
                foreach (var code in codes)
                {
                    w.Write((byte)0x20);
                    var b = new byte[80];
                    for (var i = 0; i < b.Length; i++) b[i] = 0x20;
                    Encoding.ASCII.GetBytes(code).CopyTo(b, 0);
                    w.Write(b);
                }
                w.Write((byte)0x1A);
            }
            File.WriteAllText(path + ".prj",
                "GEOGCS[\"GCS_WGS_1984\",DATUM[\"D_WGS_1984\"]]");
        }

        private static void WriteHeader(BinaryWriter w, int fileWords,
            (double MinX, double MinY, double MaxX, double MaxY) box)
        {
            WriteBigInt32(w, 9994);
            w.Write(new byte[20]);
            WriteBigInt32(w, fileWords);
            w.Write(1000);
            w.Write(5);
            w.Write(box.MinX);
            w.Write(box.MinY);
            w.Write(box.MaxX);
            w.Write(box.MaxY);
            w.Write(0.0);
            w.Write(0.0);
            w.Write(0.0);
            w.Write(0.0);
        }

        private static void WriteBigInt32(BinaryWriter w, int value)
        {
            w.Write(new[] { (byte)(value >> 24), (byte)(value >> 16),
                (byte)(value >> 8), (byte)value });
        }

        private static void Equal(double? expected, double? actual, string message)
        {
            Check(expected.HasValue == actual.HasValue, message + " nullable mismatch");
            if (expected.HasValue)
                Check(Math.Abs(expected.Value - actual!.Value) < 1e-9,
                    message + " expected " + expected + " got " + actual);
        }
        private static void Equal(double expected, double actual, string message)
            => Check(Math.Abs(expected - actual) < 1e-9,
                message + " expected " + expected + " got " + actual);
        private static void Check(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
