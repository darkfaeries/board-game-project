using Microsoft.Extensions.Logging.Abstractions;

namespace GameServer;

public class BoardBuilder
{
    private const int HexesPerExtraLandPath = 4;

    public BoardState Build(GeneratedMap map, int seed = 0, ILoggerFactory? loggerFactory = null, bool earth = false)
    {
        ArgumentNullException.ThrowIfNull(map);
        loggerFactory ??= NullLoggerFactory.Instance;

        var terrains = new TerrainGenerator().Generate(map, seed, loggerFactory.CreateLogger<TerrainGenerator>());
        var continents = ContinentPathGenerator.FindLandRegions(map);
        var landGenerator = new LandPathGenerator();
        var landLogger = loggerFactory.CreateLogger<LandPathGenerator>();
        var random = new Random(seed);
        var landPaths = new HashSet<Path>();
        foreach (var continent in continents)
        {
            int extraPathCount = continent.Count / HexesPerExtraLandPath;
            landPaths.UnionWith(landGenerator.Generate(continent, extraPathCount, random, landLogger));
        }

        var seaGenerator = new ContinentPathGenerator(loggerFactory.CreateLogger<ContinentPathGenerator>());
        var seaPaths = seaGenerator.Generate(map, continents, new Random(seed)).ToHashSet();

        seaPaths.ExceptWith(landPaths);
        return new BoardSetup(new Random(seed)).Create(terrains, continents, landPaths, seaPaths,
            earth ? EarthRegions(map) : null);
    }
    private static Func<AxialCoords, Region> EarthRegions(GeneratedMap map)
    {
        int width = map.Cells.Max(cell => (2 * cell.Coords.q + cell.Coords.r) / 3) + 1;
        int height = map.Cells.Max(cell => cell.Coords.r / 2) + 1;
        return coords =>
        {
            double x = ((2 * coords.q + coords.r) / 3 + .5) / width;
            double y = (coords.r + 1.0) / (2 * height);
            if (x < 23d / 56) return Region.America;
            if (x >= 44d / 56 && y >= 22d / 40) return Region.Australia;
            if (x <= 35d / 56 && y >= 14d / 40 && (x <= 32d / 56 || y >= 18d / 40))
                return Region.Africa;
            return Region.Eurasia;
        };
    }
}
