using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using AweMultitool.Core.BinaryIO;
using AweMultitool.Core.Formats.Scene;
using Slfx77.Multitool.Core.Maps;

namespace AweMultitool.Core.Presentation.Maps;

/// <summary>Projects original Employee of the Month GRID planes into its ordinary 640 × 480 room viewport.</summary>
/// <remarks>
/// The retail executable's 0x418460 and 0x437850 establish X-major/Z-minor storage and independent Y planes.
/// Its 0x405C50 and 0x4033F0 and OMT.dll's 0x10008250 and 0x10033380 establish inverse Euler rotation,
/// angle quantization, depth clipping and perspective. The background and perspective viewport share their
/// static origin in 0x437210, 0x43BCE0 and 0x4033F0. The taller c1l5s9 backdrop retains that viewport;
/// c2l5s4 switches both backdrop variants at the same origin (0x436250). The two 2D inspection rooms
/// have their own scrolling mode (0x4371A0, 0x43B200) and have no character records.
/// </remarks>
internal static class EotmSceneGridProjection
{
    private const int Width = 640;
    private const int Height = 480;
    private const double Near = 10;
    private const double Far = 4500;
    private const int AngleUnits = 16384;
    private const double AngleStep = 0.000383494873046875;
    private static readonly Vector4 WalkableFill = new(0.05f, 0.82f, 0.68f, 0.34f);
    private static readonly Vector4 BlockedFill = new(1f, 0.36f, 0.15f, 0.30f);
    private static readonly Vector4 Border = new(0.08f, 0.10f, 0.13f, 0.70f);

    /// <summary>Admits the engine pair whose field and display conventions have been independently verified.</summary>
    internal static bool SupportsInstall(string root, CancellationToken token)
    {
        return Matches("sb2.exe", 364544, "726D7EAC5AF42D47FB4737E1178264D01795F638BD20DB69C772422DF7C85120") &&
               Matches("OMT.dll", 4091904, "1EB51ABE5662068425ACC31B916822BEEF14ED06BF4DC2D3AAE07B05EB73D78B");

        bool Matches(string name, long length, string digest)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var paths = Directory.EnumerateFiles(root, name, new EnumerationOptions
                {
                    MatchCasing = MatchCasing.CaseInsensitive,
                    IgnoreInaccessible = true
                }).Take(2).ToArray();
                if (paths.Length != 1) return false;
                using var file = File.OpenRead(paths[0]);
                if (file.Length != length) return false;
                var actual = Convert.ToHexString(SHA256.HashData(file));
                token.ThrowIfCancellationRequested();
                return StringComparer.Ordinal.Equals(actual, digest);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }
    }

    /// <summary>Creates initially hidden per-plane, per-traversability layers without changing composed art or raw grid exports.</summary>
    internal static IReadOnlyList<MapLayer> CreateLayers(SceneDocument source, SceneComposite composite,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (source.Generation != SceneGeneration.Generation2 || !source.IsComplete ||
            !CanRegister(source.Name, composite))
        {
            return [];
        }

        var cameras = source.OfCode("CAMR").Take(2).ToArray();
        var records = source.OfCode("GRID").Take(3).ToArray();
        if (cameras.Length != 1 || records.Length != 2 || !TryReadCamera(cameras[0], out var camera))
            return [];

        var layers = new List<MapLayer>(4);
        for (var index = 0; index < records.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            var grid = ReadGrid(records[index]);
            if (grid is null || grid.IsDefault) continue;
            var height = grid.Origin.Y;
            var walkable = new List<MapShape>();
            var blocked = new List<MapShape>();
            for (var row = 0; row < grid.Side; row++)
            {
                token.ThrowIfCancellationRequested();
                for (var column = 0; column < grid.Side; column++)
                {
                    var polygon = ProjectCell(camera, grid, row, column);
                    if (polygon.Count < 3) continue;
                    var free = grid[column, row] == 0;
                    var shape = new MapShape(MapShapeKind.Polygon, polygon, Border,
                        free ? WalkableFill : BlockedFill, 1);
                    (free ? walkable : blocked).Add(shape);
                }
            }
            AddLayer(walkable, "walkable", "Walkable (0)");
            AddLayer(blocked, "blocked", "Blocked (1–3)");

            void AddLayer(List<MapShape> shapes, string kind, string label)
            {
                if (shapes.Count == 0) return;
                var id = string.Create(CultureInfo.InvariantCulture, $"scene.grid.{index}.{kind}");
                var caption = string.Create(CultureInfo.InvariantCulture, $"GRID {index + 1} · Y={height:G9} · {label}");
                layers.Add(new MapLayer(id, caption, [], shapes, visible: false));
            }
        }
        return layers;
    }

    private static bool CanRegister(string sourceName, SceneComposite composite)
    {
        if (!composite.HasUniquePrimaryBackground || composite.Image.Width != Width)
            return false;

        var scene = Path.GetFileNameWithoutExtension(sourceName);
        // The original scene's 2D inspection mode is selected by its identity, independent of artwork size.
        if (string.Equals(scene, "c2l4s0", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(scene, "c4l4s9", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (composite.Image.Height == Height && composite.AlternateBackgroundCount == 0)
            return true;

        return (string.Equals(scene, "c1l5s9", StringComparison.OrdinalIgnoreCase) &&
                composite.Image.Height == 502 && composite.AlternateBackgroundCount == 0) ||
               (string.Equals(scene, "c2l5s4", StringComparison.OrdinalIgnoreCase) &&
                composite.Image.Height == Height && composite.AlternateBackgroundCount == 1);
    }

    private static SceneWalkGrid? ReadGrid(SceneRecord record)
    {
        if (record.Length < SceneWalkGrid.HeaderLength || record.Length > SceneWalkGrid.HeaderLength + 30 * 30)
            return null;
        var data = record.Data.Span;
        if (data.Length != record.Length) return null;
        var halfExtent = LittleEndian.F32(data, 4);
        if (!float.IsInteger(halfExtent) || halfExtent is < 1 or > 15) return null;
        var side = (int)halfExtent * 2;
        if (record.Length != SceneWalkGrid.HeaderLength + side * side) return null;
        try
        {
            var grid = SceneWalkGrid.Parse(record);
            // The original engine's fixed allocation uses a maximum stride of 30.
            return grid.Side is > 0 and <= 30 && float.IsFinite(grid.CellSize) && grid.CellSize > 0 &&
                float.IsFinite(grid.Origin.X) && float.IsFinite(grid.Origin.Y) && float.IsFinite(grid.Origin.Z) &&
                grid.Cells.All(static value => value <= 3) ? grid : null;
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    private static bool TryReadCamera(SceneRecord record, out Camera camera)
    {
        camera = default;
        if (record.Version is not (22 or 23) || record.Length != (record.Version == 22 ? 272 : 274))
            return false;
        var data = record.Data.Span;
        if (data.Length != record.Length) return false;
        var position = new Point3(LittleEndian.F32(data, 6), LittleEndian.F32(data, 10), LittleEndian.F32(data, 14));
        var distance = LittleEndian.F32(data, 24);
        if (!position.IsFinite || !float.IsFinite(distance) || distance <= 0) return false;
        camera = new Camera(position, Rotation.FromDegrees(LittleEndian.I16(data, 18)),
            Rotation.FromDegrees(LittleEndian.I16(data, 20)), Rotation.FromDegrees(LittleEndian.I16(data, 22)), distance);
        return true;
    }

    private static IReadOnlyList<MapPoint> ProjectCell(Camera camera, SceneWalkGrid grid, int row, int column)
    {
        double x = grid.Origin.X + (row - (double)grid.HalfExtent) * grid.CellSize;
        double z = grid.Origin.Z + (column - (double)grid.HalfExtent) * grid.CellSize;
        var nextX = x + grid.CellSize;
        var nextZ = z + grid.CellSize;
        var y = grid.Origin.Y;
        var polygon = new List<Point3>(4)
        {
            camera.Transform(new Point3(x, y, z)),
            camera.Transform(new Point3(nextX, y, z)),
            camera.Transform(new Point3(nextX, y, nextZ)),
            camera.Transform(new Point3(x, y, nextZ))
        };
        polygon = Clip(polygon, static point => point.Z - Near);
        polygon = Clip(polygon, static point => Far - point.Z);
        for (var index = 0; index < polygon.Count; index++)
        {
            var point = polygon[index];
            polygon[index] = new Point3(Width / 2d + point.X / point.Z * camera.Distance,
                Height / 2d - point.Y / point.Z * camera.Distance, 0);
        }
        polygon = Clip(polygon, static point => point.X);
        polygon = Clip(polygon, static point => Width - point.X);
        polygon = Clip(polygon, static point => point.Y);
        polygon = Clip(polygon, static point => Height - point.Y);
        if (polygon.Count < 3 || polygon.Any(static point => !point.IsFinite)) return [];
        var area = 0d;
        for (var index = 0; index < polygon.Count; index++)
        {
            var first = polygon[index];
            var second = polygon[(index + 1) % polygon.Count];
            area += first.X * second.Y - first.Y * second.X;
        }
        if (Math.Abs(area) <= 1e-8) return [];
        return polygon.Select(static point => new MapPoint(Math.Clamp(point.X, 0, Width),
            Math.Clamp(point.Y, 0, Height))).ToArray();
    }

    /// <summary>Clips a convex polygon to one half-plane by interpolating crossing edges.</summary>
    private static List<Point3> Clip(List<Point3> polygon, Func<Point3, double> distance)
    {
        if (polygon.Count == 0) return polygon;
        var result = new List<Point3>(polygon.Count + 1);
        var previous = polygon[^1];
        var previousDistance = distance(previous);
        foreach (var current in polygon)
        {
            var currentDistance = distance(current);
            if ((previousDistance >= 0) != (currentDistance >= 0))
            {
                var amount = previousDistance / (previousDistance - currentDistance);
                result.Add(new Point3(previous.X + amount * (current.X - previous.X),
                    previous.Y + amount * (current.Y - previous.Y), previous.Z + amount * (current.Z - previous.Z)));
            }
            if (currentDistance >= 0) result.Add(current);
            previous = current;
            previousDistance = currentDistance;
        }
        return result;
    }

    private readonly record struct Point3(double X, double Y, double Z)
    {
        internal bool IsFinite => double.IsFinite(X) && double.IsFinite(Y) && double.IsFinite(Z);
    }

    private readonly record struct Rotation(double Sin, double Cos)
    {
        internal static Rotation FromDegrees(short degrees)
        {
            var angle = (-(degrees * AngleUnits / 360)) & (AngleUnits - 1);
            return angle switch
            {
                0 => new(0, 1),
                4096 => new(1, 0),
                8192 => new(0, -1),
                12288 => new(-1, 0),
                _ => new((float)Math.Sin(angle * AngleStep), (float)Math.Cos(angle * AngleStep))
            };
        }
    }

    private readonly record struct Camera(Point3 Position, Rotation X, Rotation Y, Rotation Z, double Distance)
    {
        internal Point3 Transform(Point3 world)
        {
            var dx = world.X - Position.X;
            var dy = world.Y - Position.Y;
            var dz = world.Z - Position.Z;
            var x1 = Y.Cos * dx - Y.Sin * dz;
            var z1 = Y.Sin * dx + Y.Cos * dz;
            var y2 = X.Sin * z1 + X.Cos * dy;
            var z2 = X.Cos * z1 - X.Sin * dy;
            return new Point3(Z.Sin * y2 + Z.Cos * x1, Z.Cos * y2 - Z.Sin * x1, z2);
        }
    }
}
