namespace Nexaflow.Features.Images.Map;

/// <summary>
/// The land of the world as the map draws it: every country's outline from Natural Earth's "Admin 0 - Countries" at 1:50m, public
/// domain, carried in the feature as a compact file (<c>world.basemap</c>, written by <c>tools/maps/Build-Basemap.ps1</c>) so no
/// map server is ever asked where a reader's photos were taken. Read once, the first time a map is drawn.
/// </summary>
public static class WorldOutline
{
    private const string Resource = "Nexaflow.Features.Images.Map.world.basemap";

    private static readonly Lazy<IReadOnlyList<WorldPolygon>> Read_ = new(() =>
    {
        using var stream = typeof(WorldOutline).Assembly.GetManifestResourceStream(Resource)
            ?? throw new InvalidOperationException($"The basemap '{Resource}' is not embedded.");
        return Read(stream);
    });

    /// <summary>Every polygon of every country: its outer ring, then its holes.</summary>
    public static IReadOnlyList<WorldPolygon> Polygons => Read_.Value;

    /// <summary>A basemap read from <paramref name="file"/>, as <c>Build-Basemap.ps1</c> writes it.</summary>
    /// <exception cref="InvalidDataException">It is not a basemap this build reads.</exception>
    internal static IReadOnlyList<WorldPolygon> Read(Stream file)
    {
        using var reader = new BinaryReader(file);
        if (reader.ReadUInt32() != 0x4D57584E) throw new InvalidDataException("Not a basemap.");   // "NXWM"
        if (reader.ReadUInt16() != 1) throw new InvalidDataException("A basemap of a version this build does not read.");
        reader.ReadUInt16();

        var polygons = new WorldPolygon[reader.ReadInt32()];
        for (int p = 0; p < polygons.Length; p++)
        {
            var rings = new double[reader.ReadInt32()][];
            for (int r = 0; r < rings.Length; r++)
            {
                int count = reader.ReadInt32();
                var ring = new double[2 * count];
                long lon = 0, lat = 0;
                for (int i = 0; i < count; i++)
                {
                    if (i == 0)
                    {
                        lon = reader.ReadInt32();
                        lat = reader.ReadInt32();
                    }
                    else
                    {
                        lon += Varint(reader);
                        lat += Varint(reader);
                    }
                    ring[2 * i] = lon / 1000.0;
                    ring[2 * i + 1] = lat / 1000.0;
                }
                rings[r] = ring;
            }
            polygons[p] = new WorldPolygon(rings);
        }
        return polygons;
    }

    /// <summary>A zigzag varint: seven bits a byte, the lowest first, the sign in the lowest bit.</summary>
    private static long Varint(BinaryReader reader)
    {
        ulong value = 0;
        for (int shift = 0; ; shift += 7)
        {
            byte b = reader.ReadByte();
            value |= (ulong)(b & 0x7F) << shift;
            if ((b & 0x80) == 0) break;
            if (shift > 56) throw new InvalidDataException("A basemap's number runs on past its end.");
        }
        return (long)(value >> 1) ^ -(long)(value & 1);
    }
}

/// <summary>One polygon of a country: its rings — the outer first, then its holes — each its longitudes and latitudes in turn, in degrees.</summary>
public sealed record WorldPolygon(IReadOnlyList<double[]> Rings);

/// <summary>
/// Web Mercator, the projection web maps share: the world a square from 0 to 1 each way, east to the right and north up, true to
/// shape near any place; latitudes past <see cref="MostLatitude"/> are left off, as every web map leaves them.
/// </summary>
public static class Mercator
{
    public const double MostLatitude = 85.05112878;

    public static (double X, double Y) Project(double longitude, double latitude)
    {
        double phi = Math.Clamp(latitude, -MostLatitude, MostLatitude) * Math.PI / 180;
        double x = (longitude + 180) / 360;
        double y = (1 - Math.Log(Math.Tan(phi) + 1 / Math.Cos(phi)) / Math.PI) / 2;
        return (x, y);
    }

    public static (double Longitude, double Latitude) Unproject(double x, double y)
        => (x * 360 - 180, Math.Atan(Math.Sinh(Math.PI * (1 - 2 * y))) * 180 / Math.PI);
}
