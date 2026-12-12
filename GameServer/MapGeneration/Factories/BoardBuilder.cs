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
        return new BoardSetup(new Random(seed)).Create(terrains, continents, landPaths, seaPaths, earth);
    }
}
