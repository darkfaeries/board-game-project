using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using FontStashSharp;
using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;

namespace GameClient;

public partial class MapScreen
{

    private enum BoardActionMode { None, CreateExplorer, MoveExplorer, ConvertToCamp }
    private enum TradeMode { Player, Bank }
    private enum TurnButtonAction { Roll, SetupRoll, Advance }

    private GraphicsDevice _graphicsDevice;
    private Microsoft.Xna.Framework.Content.ContentManager _content;

    private BasicEffect _effect = null!;
    private BasicEffect _textureEffect = null!;
    private SpriteBatch _spriteBatch = null!;
    private FontSystem _numberFontSystem = null!;
    private SpriteFontBase _numberFont = null!;
    private Texture2D _numberTokenTexture = null!;
    private const float NumberTokenDiameter = 0.68f;
    private const float NumberTextHeight = 0.34f;
    private readonly Dictionary<int, (string Text, Vector2 Origin, float Scale)> _numberTokenLabels = new();
    private BoardState _board = null!;

    private Mesh? _boardMesh;
    private Mesh _nodeMesh = null!;
    private TexturedMesh? _desertMesh;
    private Texture2D _desertTexture = null!;
    private TexturedMesh _regularPathMesh = null!;
    private TexturedMesh _explorationPathMesh = null!;
    private Texture2D _routeTexture = null!;
    private Rectangle _routeVisibleBounds;
    private const float RouteWidth = 0.10f;
    private Dictionary<TerrainType, Texture2D> _terrainTextures = new();
    private Dictionary<TerrainType, TexturedMesh> _terrainMeshes = new();
    private Vector2 _boardMin;
    private Vector2 _boardMax;

    // Живое состояние партии (кампы и исследователи игроков) и ресурсы для его отрисовки.
    private GameSnapshot? _snapshot;
    private Texture2D _pixel = null!;
    private Texture2D _circle = null!;
    private Texture2D _ring = null!;

    // Действия игрока на карте.
    public event Action? RollRequested;
    public event Action? SetupRollRequested;
    public event Action? EndTurnRequested;
    public event Action<AxialCoords>? InitialPlacementRequested;
    public event Action<AxialCoords>? CreateExplorerRequested;
    public event Action<AxialCoords>? ConvertExplorerToCampRequested;
    public event Action<List<AxialCoords>>? MoveExplorerRequested;
    public event Action<ProgressType>? ProgressRequested;
    public event Action<Dictionary<ResourceType, int>>? DiscardResourcesRequested;
    public event Action<Guid, Dictionary<ResourceType, int>, Dictionary<ResourceType, int>>? TradeWithPlayerRequested;
    public event Action<Guid, Guid, bool>? TradeDecisionRequested;
    public event Action<Dictionary<ResourceType, int>, ResourceType>? TradeWithBankRequested;
    public event Action? MenuRequested;
    public event Action? ReturnToMainMenuRequested;
    public bool Busy { get; set; }

    private bool _pointerReady;
    private bool _pointerWasPressed;
    private Point? _pointerPressOrigin;
    private TurnButtonAction? _pressedTurnAction;
    private string? _message;
    private bool _messageIsError;
    private float _messageSeconds;
    private BoardActionMode _boardActionMode;
    private AxialCoords? _selectedExplorer;
    private readonly List<AxialCoords> _selectedRoute = new();
    private TradeMode _tradeMode;
    private Guid? _tradeTargetId;
    private readonly Dictionary<ResourceType, int> _tradeOffer = new();
    private readonly Dictionary<ResourceType, int> _tradeRequest = new();
    private readonly Dictionary<ResourceType, int> _discardSelection = new();
    private readonly HashSet<AxialCoords> _collectedTribeNodes = new();
    private int? _tribeCounterPlayerCount;
    private ResourceType _bankResourceToGet = ResourceType.Meat;

    public GameSnapshot? Snapshot => _snapshot;
    private bool IsGameOver => _snapshot?.WinnerPlayerId is not null;

    public void Reset()
    {
        ResetResourceAnimations();
        ResetPointerInput();
        _tutorialActive = false;
        _tutorialSnapshot = null;
        _savedLiveSnapshot = null;
        _savedCollectedTribeNodes = null;
        _exploreOpen = _tradeOpen = false;
        _snapshot = null;
        _activePlayerPulseSeconds = 0f;
        _message = null;
        _messageSeconds = 0f;
        _boardActionMode = BoardActionMode.None;
        _selectedExplorer = null;
        _selectedRoute.Clear();
        _tradeMode = TradeMode.Player;
        _tradeTargetId = null;
        _tradeOffer.Clear();
        _tradeRequest.Clear();
        _discardSelection.Clear();
        _collectedTribeNodes.Clear();
        _explorerAnimations.Clear();
        _tribeCounterPlayerCount = null;
        _bankResourceToGet = ResourceType.Meat;
        Busy = false;

        if (_board is not null)
        {
            foreach (var node in _board.Nodes.Values)
            {
                node.HasTribeCounter = false;
            }
        }
    }

    public MapScreen(GraphicsDevice graphicsDevice, Microsoft.Xna.Framework.Content.ContentManager content)
    {
        _graphicsDevice = graphicsDevice;
        _content = content;
    }

    public void Initialize()
    {
        string mapDirectory = System.IO.Path.Combine(
            AppContext.BaseDirectory,
            "GameFiles",
            "Maps",
            "Default_Map");

        string hexesPath = System.IO.Path.Combine(mapDirectory, "hexes.csv");
        string nodesPath = System.IO.Path.Combine(mapDirectory, "nodes.csv");
        string pathsPath = System.IO.Path.Combine(mapDirectory, "paths.csv");

        using (var hexesReader = new StreamReader(hexesPath))
        using (var nodesReader = new StreamReader(nodesPath))
        using (var pathsReader = new StreamReader(pathsPath))
        {
            _board = ClientBoardLoader.LoadBoard(hexesReader, nodesReader, pathsReader);
        }

        Console.WriteLine($"hexes loaded: {_board.Hexes.Count}");
        Console.WriteLine($"nodes loaded: {_board.Nodes.Count}");
        Console.WriteLine($"explo paths loaded: {_board.ExplorationPaths.Count}");
    }

    public void LoadContent()
    {
        _effect = new BasicEffect(_graphicsDevice)
        {
            VertexColorEnabled = true,
        };
        _textureEffect = new BasicEffect(_graphicsDevice)
        {
            TextureEnabled = true,
            VertexColorEnabled = false,
            LightingEnabled = false,
            FogEnabled = false,
            DiffuseColor = Vector3.One,
            Alpha = 1f,
        };

        _spriteBatch = new SpriteBatch(_graphicsDevice);
        LoadPaintedArt();
        LoadActivePlayerHighlight();
        _numberFontSystem = new FontSystem();
        _numberFontSystem.AddFont(File.ReadAllBytes(System.IO.Path.Combine(ArtDirectory, "Alegreya-Bold.ttf")));
        _numberFont = _numberFontSystem.GetFont(64);
        // Independent, neutral mip chain: never inherit terrain color/sharpening settings.
        // Premultiplied-alpha area filtering keeps the painted silhouette free of halos.
        _numberTokenTexture = MapTextureProcessor.Load(_graphicsDevice,
            System.IO.Path.Combine(TileDirectory, "NumberToken.png"),
            new MapRenderSettings { EnableEnhancements = false, EnableMipmaps = true }, false);
        _pixel = new Texture2D(_graphicsDevice, 1, 1);
        _pixel.SetData(new[] { Color.White });
        _circle = CreateCircleTexture(128);
        _ring = CreateRingTexture(128);
        LoadPieceTextures();

        LoadTerrainTextures();
        _desertTexture = MapTextureProcessor.Load(_graphicsDevice,
            System.IO.Path.Combine(TileDirectory, "desertified.png"),
            new MapRenderSettings { EnableEnhancements = false, EnableMipmaps = true }, false);
        _routeTexture = MapTextureProcessor.Load(_graphicsDevice, System.IO.Path.Combine(TileDirectory, "Route.png"), _renderSettings, true);
        CreateMapSamplers();
        _routeVisibleBounds = FindVisibleBounds(_routeTexture);
        RebuildBoardMesh();
    }

    private void RebuildBoardMesh()
    {
        _boardMesh?.Dispose();
        _regularPathMesh?.Dispose();
        _explorationPathMesh?.Dispose();
        UnloadResourceHighlight();
        _boardMesh = BuildBoardMesh();
        RebuildDesertMesh();
        RebuildNodeMesh();
        LoadResourceHighlight();

        _numberTokenLabels.Clear();
        foreach (int number in _board.Hexes.Values.Select(hex => hex.NumberToken).Where(n => n > 0).Distinct())
        {
            string text = number.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var bounds = _numberFont.TextBounds(text, Vector2.Zero);
            float scale = Math.Min(NumberTextHeight / (bounds.Y2 - bounds.Y),
                NumberTokenDiameter * 0.74f / (bounds.X2 - bounds.X));
            _numberTokenLabels[number] = (text,
                new Vector2((bounds.X + bounds.X2) / 2f, (bounds.Y + bounds.Y2) / 2f), scale);
        }
    }

    public void UnloadContent()
    {
        _mapClip.Dispose();
        _boardMesh?.Dispose();
        _nodeMesh?.Dispose();
        _regularPathMesh?.Dispose();
        _explorationPathMesh?.Dispose();
        _routeTexture?.Dispose();
        _numberTokenTexture?.Dispose();
        _desertMesh?.Dispose();
        _desertTexture?.Dispose();
        _numberTokenLabels.Clear();
        _pixel?.Dispose();
        _circle?.Dispose();
        _ring?.Dispose();
        DisposeTutorialTextures();
        _campTextures?.Dispose();
        _explorerTextures?.Dispose();
        _tigerTexture?.Dispose();
        _neanderthalTexture?.Dispose();
        foreach (var mesh in _terrainMeshes.Values)
            mesh.Dispose();
        foreach (var texture in _terrainTextures.Values)
            texture.Dispose();
        foreach (var texture in _art.Values) texture.Dispose();
        UnloadActivePlayerHighlight();
        UnloadResourceHighlight();
        _effect?.Dispose();
        _textureEffect?.Dispose();
        _terrainSampler?.Dispose();
        foreach (var sampler in _terrainProfileSamplers.Values) sampler.Dispose();
        _routeSampler?.Dispose();
        _spriteBatch?.Dispose();
        _numberFontSystem?.Dispose();
    }

    private Mesh? BuildBoardMesh()
    {
        var mb = new MeshBuilder();
        bool hasUntexturedHexes = false;
        var tileBuilders = _board.Hexes.Values
            .Select(hex => hex.Terrain)
            .Where(_terrainTextures.ContainsKey)
            .Distinct()
            .ToDictionary(
            terrain => terrain,
            _ => new TexturedMeshBuilder());
        var regularPaths = new TexturedMeshBuilder();
        var explorationPaths = new TexturedMeshBuilder();

        foreach (var hex in _board.Hexes.Values)
        {
            Vector2 center = HexLayout.ToWorld(hex.Coords);
            foreach (Vector2 corner in HexLayout.HexCorners(hex.Coords))
                mb.IncludePoint(corner);

            if (tileBuilders.TryGetValue(hex.Terrain, out var tileBuilder))
            {
                Texture2D texture = _terrainTextures[hex.Terrain];
                tileBuilder.AddHexagon(center, HexLayout.HexCorners(hex.Coords), 1f,
                    texture.Width, texture.Height, new Vector2(0.5f));
            }
            else
            {
                mb.AddHexagon(center, 1f, TerrainColor(hex.Terrain));
                hasUntexturedHexes = true;
            }

        }

        foreach (var path in RenderablePaths(_board))
        {
            if (_board.ExplorationPaths.ContainsKey(path))
                AddExplorationPath(explorationPaths, path);
            else
                AddRegularPath(regularPaths, path);
        }

        _regularPathMesh = regularPaths.Build(_graphicsDevice);
        _explorationPathMesh = explorationPaths.Build(_graphicsDevice);

        // A camp or explorer can occupy an edge node. Fit the full piece and its glow.
        var pieceMargin = new Vector2(Math.Max(CampSize, ExplorerSize) / 2f + .12f);
        foreach (var node in _board.Nodes.Values)
        {
            Vector2 position = HexLayout.ToWorld(node.Coords);
            mb.IncludePoint(position - pieceMargin);
            mb.IncludePoint(position + pieceMargin);
        }
        _boardMin = mb.Min;
        _boardMax = mb.Max;
        foreach (var mesh in _terrainMeshes.Values)
            mesh.Dispose();
        _terrainMeshes = tileBuilders.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.Build(_graphicsDevice));
        // With textured terrain and sprite tokens, this builder contains only bounds.
        return hasUntexturedHexes ? mb.Build(_graphicsDevice) : null;
    }

    private void RebuildDesertMesh()
    {
        _desertMesh?.Dispose();
        _desertMesh = null;
        var deserts = _board.Hexes.Values.Where(hex => hex.IsDesertified).ToArray();
        if (deserts.Length == 0) return;

        var builder = new TexturedMeshBuilder();
        foreach (var hex in deserts)
            builder.AddHexagon(HexLayout.ToWorld(hex.Coords), HexLayout.HexCorners(hex.Coords), 1f,
                _desertTexture.Width, _desertTexture.Height, new Vector2(.5f));

        _desertMesh = builder.Build(_graphicsDevice);
    }

    private void LoadTerrainTextures()
    {
        var files = new Dictionary<TerrainType, string>
        {
            [TerrainType.Mountains] = "Mountains.png",
            [TerrainType.Hills] = "Hills.png",
            [TerrainType.Plains] = "Plains.png",
            [TerrainType.Forest] = "Forest.png",
        };
        foreach (var (terrain, file) in files)
            _terrainTextures[terrain] = MapTextureProcessor.Load(_graphicsDevice, System.IO.Path.Combine(TileDirectory, file), _renderSettings, false, terrain);
    }

    private static readonly string TileDirectory = System.IO.Path.Combine(AppContext.BaseDirectory, "assets", "tiles");

    private static IEnumerable<Path> RenderablePaths(BoardState board)
    {
        var pathsAdded = new HashSet<Path>();
        foreach (var node in board.Nodes.Values)
        foreach (var other in node.Coords.NodeGetNodeNeighbors())
        {
            if (!board.Nodes.ContainsKey(other)) continue;
            var path = new Path(node.Coords, other);
            if (!board.BlockedPaths.Contains(path) && pathsAdded.Add(path))
                yield return path;
        }
    }

    private void AddExplorationPath(TexturedMeshBuilder mb, Path path)
    {
        AddTexturedPath(mb, path, RouteWidth * 1.08f);
    }

    private void AddRegularPath(TexturedMeshBuilder mb, Path path)
    {
        AddTexturedPath(mb, path, RouteWidth);
    }

    private void AddTexturedPath(TexturedMeshBuilder mb, Path path, float width)
    {
        mb.AddPath(HexLayout.ToWorld(path.from), HexLayout.ToWorld(path.to), width,
            _routeVisibleBounds, _routeTexture.Width, _routeTexture.Height);
    }

    private static Rectangle FindVisibleBounds(Texture2D texture)
    {
        var pixels = new Color[texture.Width * texture.Height];
        texture.GetData(pixels);
        int left = texture.Width, top = texture.Height, right = -1, bottom = -1;
        for (int y = 0; y < texture.Height; y++)
        for (int x = 0; x < texture.Width; x++)
        {
            if (pixels[y * texture.Width + x].A < 8) continue;
            left = Math.Min(left, x);
            right = Math.Max(right, x);
            top = Math.Min(top, y);
            bottom = Math.Max(bottom, y);
        }
        if (right < left) throw new InvalidDataException("Route.png contains no visible pixels.");
        return new Rectangle(left, top, right - left + 1, bottom - top + 1);
    }

    private Mesh BuildNodeMesh()
    {
        var mb = new MeshBuilder();
        foreach (var node in _board.Nodes.Values) AddNode(mb, node);
        return mb.Build(_graphicsDevice);
    }

    private static void AddNode(MeshBuilder mb, Node node)
    {
        Vector2 p = HexLayout.ToWorld(node.Coords);

        if (node.Tribe is Tribe tribe && node.HasTribeCounter)
        {
            mb.AddCircle(p, 0.22f, TribeColor(tribe));
            if (node.CanSettle3p)
            {
                mb.AddUpTriangle(p, 0.22f, TribeColor(tribe));
                mb.AddUpTriangleOutline(p, 0.22f, 0.03f, Color.Black);
            }
        }
        else if (node.IsStartSpace)
        {
            mb.AddCircle(p, 0.22f, Color.Black);
        }
        else
        {
            mb.AddCircle(p, 0.045f, new Color(240, 180, 90));
        }
    }

    public void Update(GameTime gameTime, bool windowActive)
    {
        UpdateResourceAnimations((float)gameTime.ElapsedGameTime.TotalSeconds);
        UpdateExplorerAnimations((float)gameTime.ElapsedGameTime.TotalSeconds);
        _activePlayerPulseSeconds = (_activePlayerPulseSeconds +
            (float)gameTime.ElapsedGameTime.TotalSeconds) % ActivePlayerPulsePeriod;
        if (_tutorialActive)
        {
            UpdateTutorial(gameTime, windowActive);
            return;
        }

        if (_message is not null)
        {
            _messageSeconds -= (float)gameTime.ElapsedGameTime.TotalSeconds;
            if (_messageSeconds <= 0f)
                _message = null;
        }

        UpdateResourceHighlight((float)gameTime.ElapsedGameTime.TotalSeconds, windowActive ? HudMouse : null);
        UpdatePointerInput(windowActive ? HudMouse : null, Mouse.GetState());
    }

    public void ResetPointerInput()
    {
        _dragPoint = null;
        _lastWheel = null;
        ResetResourceHighlight();
        _pointerReady = false;
        _pointerWasPressed = false;
        _pointerPressOrigin = null;
        _pressedTurnAction = null;
    }

    private void UpdatePointerInput(Point? point, MouseState mouse)
    {
        if (point is not { } cursor || !DesignArea.Contains(cursor))
        {
            ResetPointerInput();
            return;
        }

        UpdateCamera(cursor, mouse);
        bool pressed = mouse.LeftButton == ButtonState.Pressed;
        if (pressed && !_pointerWasPressed)
        {
            _pointerPressOrigin = _pointerReady ? cursor : null;
            _pressedTurnAction = _pointerReady && EndTurnButton.Contains(cursor) ? AvailableTurnAction : null;
        }
        else if (!pressed)
        {
            // A release after focus or turn changes cannot trigger the newly enabled action.
            bool click = _pointerPressOrigin is { } origin &&
                         (_tutorialActive ||
                          (EndTurnButton.Contains(cursor)
                              ? _pressedTurnAction is { } action && action == AvailableTurnAction
                              : !EndTurnButton.Contains(origin)));
            _pointerPressOrigin = null;
            _pressedTurnAction = null;
            _pointerReady = true;
            if (click) HandleClick(cursor);
        }

        _pointerWasPressed = pressed;
    }

    private void HandleClick(Point point)
    {
        if (_tutorialActive)
        {
            HandleTutorialClick(point);
            return;
        }
        if (IsGameOver)
        {
            if (VictoryMainMenuButtonBounds.Contains(point)) ReturnToMainMenuRequested?.Invoke();
            return;
        }
        if (MenuButton.Contains(point)) { MenuRequested?.Invoke(); return; }
        if (_snapshot is null || Busy) return;
        if (MyChoice is { } choice) { HandleExplorationClick(choice, point); return; }
        if (HasIncomingTradeForMe) { HandleIncomingTradeClick(point); return; }
        if (HasPendingDiscards)
        {
            if (HasPendingDiscard) HandleDiscardClick(point);
            return;
        }
        if (EndTurnButton.Contains(point))
        {
            if (AvailableTurnAction == TurnButtonAction.Roll) RollRequested?.Invoke();
            else if (AvailableTurnAction == TurnButtonAction.SetupRoll) SetupRollRequested?.Invoke();
            else if (AvailableTurnAction == TurnButtonAction.Advance) EndTurnRequested?.Invoke();
            return;
        }
        if (TradeButton.Contains(point) && CanTrade)
        {
            _tradeOpen = !_tradeOpen;
            EnsureTradePartner();
            return;
        }
        if (_tradeOpen && CanTrade && HandleTradeClick(point)) return;
        if (CanBuild)
        {
            if (HandleBoardActionButtonClick(point) || HandleProgressClick(point)) return;
        }
        if (!MapArea.Contains(point)) return;
        if (CanPlaceInitialCamp) HandleInitialPlacementClick(point);
        else if (CanBuild && _boardActionMode != BoardActionMode.None) HandleBoardNodeClick(point);
    }

    private bool CanRoll =>
        !IsGameOver && !Busy && _snapshot is not null && _snapshot.IsMyTurn &&
        _snapshot.Status == GameStatus.Playing &&
        _snapshot.Phase == TurnPhase.Roll && !_snapshot.RollUsed;

    private bool CanEndTurn => !IsGameOver && !Busy && _snapshot?.IsMyTurn == true &&
                               _snapshot.Status == GameStatus.Playing && !HasPendingDiscards && !HasPendingTrade &&
                               (_snapshot.Phase != TurnPhase.Roll || _snapshot.RollUsed);

    private TurnButtonAction? AvailableTurnAction =>
        HasPendingDiscards || HasPendingTrade ? null :
        CanRollSetupDice ? TurnButtonAction.SetupRoll :
        CanRoll ? TurnButtonAction.Roll : CanEndTurn ? TurnButtonAction.Advance : null;

    private bool CanBuild => !IsGameOver && !Busy && _snapshot?.IsMyTurn == true &&
                             _snapshot.Status == GameStatus.Playing &&
                             _snapshot.Phase == TurnPhase.Actions;
    private bool CanTrade => !IsGameOver && !Busy && _snapshot?.IsMyTurn == true &&
                             _snapshot.Status == GameStatus.Playing &&
                             _snapshot.Phase == TurnPhase.Trade;
    private bool CanRollSetupDice => !IsGameOver && !Busy &&
        _snapshot is { Status: GameStatus.Setup, Phase: TurnPhase.SetupRoll, YouPlayerId: Guid playerId, Setup: { } setup } &&
        setup.PlayersToRoll.Contains(playerId);

    private bool CanPlaceInitialCamp => !IsGameOver && !Busy && _snapshot?.Status == GameStatus.Setup &&
                                        _snapshot.Phase != TurnPhase.SetupRoll && _snapshot.IsMyTurn;
    private bool HasPendingTrade => _snapshot?.PendingTrade is not null;
    private bool HasIncomingTradeForMe => _snapshot?.PendingTrade is { } trade &&
                                          _snapshot.YouPlayerId is Guid myId &&
                                          trade.TargetPlayerId == myId;
    private bool HasPendingDiscard => _snapshot?.You?.DiscardResourcesRequired is > 0;
    private bool HasPendingDiscards => _snapshot?.Players.Any(player => player.DiscardResourcesRequired is > 0) == true;
    private static Rectangle ProgressRowBounds(int index) => new(1510, 414 + index * 44, 344, 44);

    private bool HandleProgressClick(Point point)
    {
        for (int i = 0; i < ProgressTypes.Length; i++)
        {
            if (!ProgressRowBounds(i).Contains(point)) continue;

            var progressType = ProgressTypes[i];
            if (_snapshot?.You is not { } player) return true;

            int level = player.ProgressLevel(progressType);
            if (level >= GameConstants.MaxProgressLevel)
            {
                ShowMessage("Этот параметр уже достиг максимального уровня.");
                return true;
            }

            if (!HasResources(player, ProgressCost(level + 1)))
            {
                ShowMessage("Не хватает ресурсов для повышения параметра.");
                return true;
            }

            ProgressRequested?.Invoke(progressType);
            return true;
        }

        return false;
    }

    private static readonly ProgressType[] ProgressTypes =
    {
        ProgressType.Food,
        ProgressType.Hunting,
        ProgressType.Shelter,
        ProgressType.Clothing,
    };

    private static readonly (ResourceType Resource, int Amount)[][] ProgressCosts =
    {
        new[] { (ResourceType.Flint, 1) },
        new[] { (ResourceType.Bone, 1) },
        new[] { (ResourceType.Bone, 1), (ResourceType.Flint, 1) },
        new[] { (ResourceType.Bone, 1), (ResourceType.Flint, 1) },
        new[] { (ResourceType.Hides, 1), (ResourceType.Bone, 1), (ResourceType.Flint, 1) }
    };

    private static (ResourceType Resource, int Amount)[] ProgressCost(int targetLevel) =>
        targetLevel >= 1 && targetLevel <= ProgressCosts.Length
            ? ProgressCosts[targetLevel - 1]
            : Array.Empty<(ResourceType, int)>();

    private static string ProgressName(ProgressType progressType) => progressType switch
    {
        ProgressType.Food => "Пища",
        ProgressType.Hunting => "Охота",
        ProgressType.Shelter => "Жилище",
        ProgressType.Clothing => "Одежда",
        _ => progressType.ToString(),
    };

    private bool HasMoveRoute => _boardActionMode == BoardActionMode.MoveExplorer && _selectedRoute.Count > 1;

    private bool CanConfirmMove => HasMoveRoute && !IsOccupied(_selectedRoute[^1]);
    private const string ContinueRouteHint = "Через занятый узел можно пройти. Завершите путь на свободном узле.";

    private bool HandleBoardActionButtonClick(Point point)
    {
        if (ExploreButton.Contains(point))
        {
            if (CanConfirmMove)
            {
                MoveExplorerRequested?.Invoke(new List<AxialCoords>(_selectedRoute));
                SelectBoardAction(BoardActionMode.None);
            }
            else if (HasMoveRoute) ShowMessage(ContinueRouteHint, isError: false);
            else _exploreOpen = !_exploreOpen;
            return true;
        }

        if (CampButton.Contains(point)) SelectBoardAction(BoardActionMode.ConvertToCamp);
        else if (_exploreOpen && ExplorerOption(0).Contains(point)) SelectBoardAction(BoardActionMode.CreateExplorer);
        else if (_exploreOpen && ExplorerOption(1).Contains(point)) SelectBoardAction(BoardActionMode.MoveExplorer);
        else return false;
        return true;
    }

    private void SelectBoardAction(BoardActionMode mode)
    {
        _exploreOpen = false;
        _boardActionMode = _boardActionMode == mode ? BoardActionMode.None : mode;
        _selectedExplorer = null;
        _selectedRoute.Clear();
        var instruction = _boardActionMode switch
        {
            BoardActionMode.CreateExplorer => "Нажмите на свободный узел рядом с вашим лагерем.",
            BoardActionMode.MoveExplorer => "Выберите своего исследователя, затем соседний узел.",
            BoardActionMode.ConvertToCamp => "Нажмите на своего исследователя у племени.",
            _ => null,
        };
        if (instruction is null) _message = null;
        else ShowMessage(instruction, isError: false);
    }

    private void HandleBoardNodeClick(Point screenPoint)
    {
        if (_snapshot?.You is not { } me) return;

        var clickedNode = GetNodeAtScreenPoint(screenPoint);
        if (clickedNode is null) return;
        var coords = clickedNode.Coords;

        switch (_boardActionMode)
        {
            case BoardActionMode.CreateExplorer:
                if (!CanApplyActionAtNode(clickedNode, me, out var createError))
                {
                    ShowMessage(createError);
                    return;
                }
                CreateExplorerRequested?.Invoke(coords);
                _boardActionMode = BoardActionMode.None;
                break;

            case BoardActionMode.ConvertToCamp:
                if (!CanApplyActionAtNode(clickedNode, me, out var convertError))
                {
                    ShowMessage(convertError);
                    return;
                }
                ConvertExplorerToCampRequested?.Invoke(coords);
                _boardActionMode = BoardActionMode.None;
                break;

            case BoardActionMode.MoveExplorer:
                if (_selectedExplorer is null)
                {
                    if (!CanApplyActionAtNode(clickedNode, me, out var selectError))
                    {
                        ShowMessage(selectError);
                        return;
                    }

                    _selectedExplorer = coords;
                    _selectedRoute.Clear();
                    _selectedRoute.Add(coords);
                    ShowMessage("Выбирайте соседние узлы. Последний узел должен быть свободным.", isError: false);
                    return;
                }

                if (_selectedRoute.Any(position => position.Equals(coords)))
                {
                    int routeIndex = _selectedRoute.FindIndex(position => position.Equals(coords));
                    if (routeIndex >= 0 && routeIndex < _selectedRoute.Count - 1)
                    {
                        _selectedRoute.RemoveRange(routeIndex + 1, _selectedRoute.Count - routeIndex - 1);
                        ShowRouteHint();
                    }
                    return;
                }

                if (!CanAppendMoveStep(coords, me, out var moveError))
                    ShowMessage(moveError);
                else
                {
                    _selectedRoute.Add(coords);
                    ShowRouteHint();
                }
                break;
        }
    }

    private void ShowRouteHint()
    {
        if (!HasMoveRoute) ShowMessage("Выберите соседний узел.", isError: false);
        else if (!CanConfirmMove) ShowMessage(ContinueRouteHint, isError: false);
        else ShowMessage($"Шагов в маршруте: {_selectedRoute.Count - 1}. Нажмите «Переместить».", isError: false);
    }

    private bool HandleInitialPlacementClick(Point screenPoint)
    {
        var node = GetNodeAtScreenPoint(screenPoint);
        if (node is null) return false;

        if (!node.IsStartSpace)
        {
            ShowMessage("Начальный лагерь можно поставить только на выделенный стартовый узел.");
            return true;
        }

        if (IsOccupied(node.Coords))
        {
            ShowMessage("Этот узел уже занят. Выберите другой стартовый узел.");
            return true;
        }

        InitialPlacementRequested?.Invoke(node.Coords);
        return true;
    }

    private Node? GetNodeAtScreenPoint(Point screenPoint)
    {
        if (!MapArea.Contains(screenPoint) || _dragPoint != null) return null;
        Matrix inverse = Matrix.Invert(BoardToHud);
        Vector2 worldPoint = Vector2.Transform(new Vector2(screenPoint.X, screenPoint.Y), inverse);

        Node? closestNode = null;
        float bestDistance = 0.42f;
        foreach (var node in _board.Nodes.Values)
        {
            float distance = Vector2.Distance(worldPoint, HexLayout.ToWorld(node.Coords));
            if (distance >= bestDistance) continue;

            bestDistance = distance;
            closestNode = node;
        }

        return closestNode;
    }

    private void DrawHoveredActionTarget()
    {
        if (_tutorialActive)
        {
            DrawTutorialBoardHighlights();
            return;
        }
        if (_snapshot?.Status == GameStatus.Setup)
        {
            if (!CanPlaceInitialCamp) return;

            var hovered = GetNodeAtScreenPoint(HudMouse);
            foreach (var startNode in _board.Nodes.Values.Where(candidate => candidate.IsStartSpace && !IsOccupied(candidate.Coords)))
            {
                var position = HexLayout.ToWorld(startNode.Coords);
                bool isHovered = startNode == hovered;
                DrawRing(
                    position,
                    isHovered ? 0.82f : 0.7f,
                    isHovered ? new Color(255, 218, 112) : new Color(184, 221, 153),
                    isHovered ? 0.95f : 0.7f);

                if (isHovered)
                    DrawDisc(position, 0.38f, new Color(255, 218, 112) * 0.18f);
            }
            return;
        }

        if (!CanBuild || _boardActionMode == BoardActionMode.None || _snapshot?.You is not { } me)
            return;

        var node = GetNodeAtScreenPoint(HudMouse);
        if (node is not null && CanApplyActionAtNode(node, me, out _))
            DrawDisc(HexLayout.ToWorld(node.Coords), 0.92f, new Color(135, 245, 120) * 0.45f);
    }

    private bool CanApplyActionAtNode(Node node, PlayerSnapshot me, out string error)
    {
        var coords = node.Coords;
        switch (_boardActionMode)
        {
            case BoardActionMode.CreateExplorer:
                if (!HasResources(me, (ResourceType.Meat, 1), (ResourceType.Hides, 1)))
                    error = "Для исследователя нужны мясо и шкуры.";
                else if (me.Explorers.Count >= 2)
                    error = "У вас уже два исследователя.";
                else if (IsOccupied(coords))
                    error = "Узел уже занят.";
                else if (!coords.NodeGetNodeNeighbors().Any(c => me.Camps.Any(camp => camp.Q == c.q && camp.R == c.r)))
                    error = "Исследователя можно поставить рядом со своим лагерем.";
                else
                {
                    error = string.Empty;
                    return true;
                }
                return false;

            case BoardActionMode.ConvertToCamp:
                if (!IsOwnExplorerAt(me, coords))
                    error = "Выберите своего исследователя.";
                else if (!HasResources(me,
                             (ResourceType.Hides, 1), (ResourceType.Bone, 1), (ResourceType.Flint, 1)))
                    error = "Для лагеря нужны шкуры, кость и кремень.";
                else if (!node.HasTribeCounter || node.Tribe is null)
                    error = "Лагерь можно построить только на узле с племенем.";
                else
                {
                    error = string.Empty;
                    return true;
                }
                return false;

            case BoardActionMode.MoveExplorer:
                if (_selectedExplorer is null)
                {
                    if (!IsOwnExplorerAt(me, coords))
                        error = "Выберите своего исследователя.";
                    else if (!HasResources(me, (ResourceType.Meat, 1)))
                        error = "Для перемещения нужно мясо.";
                    else
                    {
                        error = string.Empty;
                        return true;
                    }
                    return false;
                }
                return CanAppendMoveStep(coords, me, out error);

            default:
                error = "Сначала выберите действие.";
                return false;
        }
    }

    private bool CanAppendMoveStep(AxialCoords coords, PlayerSnapshot player, out string error)
    {
        if (_selectedRoute.Count == 0)
        {
            error = "Сначала выберите своего исследователя.";
            return false;
        }

        var from = _selectedRoute[^1];
        var path = new Path(from, coords);
        int steps = _selectedRoute.Count;
        int movementRange = 2 + player.ProgressLevel(ProgressType.Food);
        int meatCost = (steps + movementRange - 1) / movementRange;

        if (!from.NodeGetNodeNeighbors().Contains(coords))
            error = "Следующий узел маршрута должен быть соседним.";
        else if (_board.BlockedPaths.Contains(path))
            error = "Этот проход закрыт.";
        else if (!HasResources(player, (ResourceType.Meat, meatCost)))
            error = $"Для маршрута длиной {steps} нужен {meatCost} мяса.";
        else if (_board.ExplorationPaths.TryGetValue(path, out var explorationPath) &&
                 (player.ProgressLevel(ProgressType.Clothing) < explorationPath.ClothingRequirement ||
                  player.ProgressLevel(ProgressType.Shelter) < explorationPath.ShelterRequirement))
            error = "Не хватает уровня одежды или жилища для этого пути.";
        else
        {
            error = string.Empty;
            return true;
        }

        return false;
    }

    private bool IsOccupied(AxialCoords coords) => _snapshot?.Players.Any(player =>
        player.Camps.Any(camp => camp.Q == coords.q && camp.R == coords.r) ||
        player.Explorers.Any(explorer => explorer.Q == coords.q && explorer.R == coords.r)) == true;

    private static bool IsOwnExplorerAt(PlayerSnapshot player, AxialCoords coords) =>
        player.Explorers.Any(explorer => explorer.Q == coords.q && explorer.R == coords.r);

    private static bool HasResources(PlayerSnapshot player, params (ResourceType Resource, int Amount)[] cost) =>
        cost.All(item => player.Resource(item.Resource) >= item.Amount);

    private static void AdjustTradeAmount(Dictionary<ResourceType, int> dict, ResourceType resource, int delta, int max)
    {
        dict.TryGetValue(resource, out int current);
        int next = Math.Clamp(current + delta, 0, Math.Max(0, max));
        if (next == 0) dict.Remove(resource);
        else dict[resource] = next;
    }

    private void SubmitTrade()
    {
        var offer = new Dictionary<ResourceType, int>(_tradeOffer);
        var request = new Dictionary<ResourceType, int>(_tradeRequest);

        if (_tradeMode == TradeMode.Player)
        {
            if (_tradeTargetId is not Guid targetId)
            {
                ShowMessage("Выберите игрока для обмена.");
                return;
            }
            if (offer.Count == 0 && request.Count == 0)
            {
                ShowMessage("Выберите хотя бы один ресурс.");
                return;
            }
            if (offer.Keys.Any(request.ContainsKey))
            {
                ShowMessage("Нельзя отдавать и просить один и тот же ресурс.");
                return;
            }

            TradeWithPlayerRequested?.Invoke(targetId, offer, request);
        }
        else
        {
            if (offer.Count == 0)
            {
                ShowMessage("Сначала выберите ресурсы для обмена.");
                return;
            }
            if (offer.Count != 3)
            {
                ShowMessage("По правилам сервера для обмена с банком нужны 3 разных вида ресурсов.");
                return;
            }

            TradeWithBankRequested?.Invoke(offer, _bankResourceToGet);
        }

        _tradeOffer.Clear();
        _tradeRequest.Clear();
    }

    public void Draw(GameTime gameTime)
    {
        if (!CanShowResourceHighlight) ResetResourceHighlight();
        _graphicsDevice.Clear(new Color(32, 27, 25));
        var viewport = _graphicsDevice.Viewport;
        _spriteBatch.Begin(transformMatrix: HudToScreen, samplerState: SamplerState.LinearClamp);
        Art("backdrop", DesignArea);
        _spriteBatch.End();

        _effect.Projection = Matrix.CreateOrthographicOffCenter(0, viewport.Width, viewport.Height, 0, 0, 1);
        Matrix world = BoardToHud * HudToScreen;
        _effect.World = world;
        _textureEffect.Projection = _effect.Projection;
        _textureEffect.World = world;

        var previousClip = _graphicsDevice.ScissorRectangle;
        var topLeft = Vector2.Transform(MapArea.Location.ToVector2(), HudToScreen).ToPoint();
        var bottomRight = Vector2.Transform((MapArea.Location + MapArea.Size).ToVector2(), HudToScreen).ToPoint();
        _graphicsDevice.ScissorRectangle = new Rectangle(viewport.Bounds.Location + topLeft, bottomRight - topLeft);
        _graphicsDevice.RasterizerState = _mapClip;
        _graphicsDevice.DepthStencilState = DepthStencilState.None;
        _graphicsDevice.BlendState = BlendState.AlphaBlend;
        _graphicsDevice.SamplerStates[0] = _terrainSampler;
        foreach (var (terrain, mesh) in _terrainMeshes)
        {
            _graphicsDevice.SamplerStates[0] = _terrainProfileSamplers.TryGetValue(terrain, out var sampler) ? sampler : _terrainSampler;
            _textureEffect.DiffuseColor = new Vector3(ResourceTerrainBrightness(terrain));
            mesh.Draw(_graphicsDevice, _textureEffect, _terrainTextures[terrain]);
        }
        _textureEffect.DiffuseColor = Vector3.One;
        _boardMesh?.Draw(_graphicsDevice, _effect);
        DrawResourceTerrainHighlight(world);
        DrawProductionTiles(world);

        if (_desertMesh is not null)
        {
            _graphicsDevice.BlendState = BlendState.AlphaBlend;
            _graphicsDevice.SamplerStates[0] = _terrainSampler;
            _textureEffect.DiffuseColor = new Vector3(1f - ResourceTerrainDimming * _resourceHighlightAlpha);
            _desertMesh.Draw(_graphicsDevice, _textureEffect, _desertTexture);
            _textureEffect.DiffuseColor = Vector3.One;
        }

        _graphicsDevice.BlendState = BlendState.AlphaBlend;
        _graphicsDevice.SamplerStates[0] = _routeSampler;
        _regularPathMesh.Draw(_graphicsDevice, _textureEffect, _routeTexture);
        _textureEffect.DiffuseColor = new Vector3(0.88f, 0.94f, 1f);
        _explorationPathMesh.Draw(_graphicsDevice, _textureEffect, _routeTexture);
        _textureEffect.DiffuseColor = Vector3.One;
        // Golden edges remain visible over Route; tokens, nodes and pieces stay above them.
        DrawResourceTerrainContours();

        _spriteBatch.Begin(transformMatrix: world, rasterizerState: _mapClip, samplerState: SamplerState.LinearClamp);
        foreach (var hex in _board.Hexes.Values)
            DrawNumberToken(hex);
        _spriteBatch.End();
        // Keep tribe markers above terrain effects and number tokens.
        _nodeMesh.Draw(_graphicsDevice, _effect);
        _spriteBatch.Begin(transformMatrix: world, rasterizerState: _mapClip, samplerState: SamplerState.LinearClamp);
        DrawHoveredActionTarget();
        DrawSelectedRoute();
        DrawExplorationCounters();
        DrawPieces();
        _spriteBatch.End();

        _graphicsDevice.RasterizerState = RasterizerState.CullNone;
        _graphicsDevice.ScissorRectangle = previousClip;
        DrawHud();
    }

    private void DrawNumberToken(Hex hex)
    {
        if (hex.IsDesertified || hex.NumberToken <= 0) return;

        Vector2 center = HexLayout.ToWorld(hex.Coords);
        if (_snapshot?.Exploration is { } state &&
            (hex.Coords.Equals(state.Tiger) || hex.Coords.Equals(state.Neanderthal)))
            center.X -= .38f;
        float productionAlpha = ProductionTokenAlpha(hex.Coords);
        if (productionAlpha > 0)
            DrawDisc(center, NumberTokenDiameter * 1.3f, ResourceGlowColor * (.35f * productionAlpha));
        _spriteBatch.Draw(_numberTokenTexture, center, null, Color.White, 0f,
            new Vector2(_numberTokenTexture.Width / 2f, _numberTokenTexture.Height / 2f),
            NumberTokenDiameter / _numberTokenTexture.Width, SpriteEffects.None, 0f);
        if (productionAlpha > 0)
            _spriteBatch.Draw(_numberTokenTexture, center, null, new Color(40, 32, 20, 0) * productionAlpha, 0f,
                new Vector2(_numberTokenTexture.Width / 2f, _numberTokenTexture.Height / 2f),
                NumberTokenDiameter / _numberTokenTexture.Width, SpriteEffects.None, 0f);

        var label = _numberTokenLabels[hex.NumberToken];
        Color color = hex.NumberToken is 6 or 8
            ? new Color(181, 28, 18)
            : new Color(56, 32, 13);
        _spriteBatch.DrawString(_numberFont, label.Text, center, color, 0f,
            label.Origin, new Vector2(label.Scale));
    }

    /// <summary>
    /// Применяет полученное состояние: запоминает, где стоят кампы и исследователи.
    /// </summary>
    public void ApplySnapshot(GameSnapshot snapshot, BoardState? board)
    {
        if (board != null && board != _board)
        {
            ResetPointerInput();
            _zoom = 1f;
            _pan = Vector2.Zero;
            _board = board;
            _tribeCounterPlayerCount = null;
            RebuildBoardMesh();
        }

        if (snapshot.Exploration is { } exploration)
        {
            bool desertChanged = false;
            foreach (var hex in _board.Hexes.Values)
            {
                bool isDesertified = exploration.Deserts.Contains(hex.Coords);
                if (hex.IsDesertified == isDesertified) continue;
                hex.IsDesertified = isDesertified;
                desertChanged = true;
            }
            if (desertChanged) RebuildDesertMesh();
        }
        ApplyResourceProductionSnapshot(snapshot);
        if (_snapshot?.GameCode != snapshot.GameCode)
        {
            _pointerPressOrigin = null;
            _collectedTribeNodes.Clear();
            if (_snapshot is not null)
            {
                _explorerAnimations.Clear();
            }
            _tribeCounterPlayerCount = null;
        }

        if (_snapshot?.Phase != snapshot.Phase || _snapshot?.CurrentPlayerId != snapshot.CurrentPlayerId || _snapshot?.Status != snapshot.Status)
        {
            _pointerPressOrigin = null;
            _exploreOpen = _tradeOpen = false;
            if (_boardActionMode != BoardActionMode.None) _message = null;
            _boardActionMode = BoardActionMode.None;
            _selectedRoute.Clear();
            _selectedExplorer = null;
        }
        _snapshot = snapshot;
        if (_tradeOpen) EnsureTradePartner();
        if (snapshot.Status is GameStatus.Setup or GameStatus.Playing &&
            _tribeCounterPlayerCount != snapshot.Players.Count)
        {
            _tribeCounterPlayerCount = snapshot.Players.Count;
            UpdateTribeCountersForPlayerCount(snapshot.Players.Count);
        }

        if (IsGameOver)
        {
            _boardActionMode = BoardActionMode.None;
            _selectedExplorer = null;
            _selectedRoute.Clear();
            _tradeOffer.Clear();
            _discardSelection.Clear();
        }
        if (!HasPendingDiscard)
            _discardSelection.Clear();
    }

    public void MarkTribeCollected(AxialCoords nodeCoords)
    {
        if (!_collectedTribeNodes.Add(nodeCoords))
            return;

        if (_board.Nodes.TryGetValue(nodeCoords, out var node) && node.HasTribeCounter)
        {
            node.HasTribeCounter = false;
            RebuildNodeMesh();
        }
    }

    private void UpdateTribeCountersForPlayerCount(int playerCount)
    {
        bool changed = false;
        foreach (var node in _board.Nodes.Values)
        {
            bool hasCounter = !_collectedTribeNodes.Contains(node.Coords) &&
                              (playerCount == 3 ? node.CanSettle3p : node.CanSettle);
            if (node.HasTribeCounter == hasCounter)
                continue;

            node.HasTribeCounter = hasCounter;
            changed = true;
        }

        if (changed)
            RebuildNodeMesh();
    }

    private void RebuildNodeMesh()
    {
        var oldNodeMesh = _nodeMesh;
        _nodeMesh = BuildNodeMesh();
        oldNodeMesh?.Dispose();
    }

    public void ShowMessage(string message, bool isError = true)
    {
        _message = message;
        _messageIsError = isError;
        _messageSeconds = 8f;
    }

    private void DrawSelectedRoute()
    {
        for (int i = 1; i < _selectedRoute.Count; i++)
        {
            var from = HexLayout.ToWorld(_selectedRoute[i - 1]);
            var to = HexLayout.ToWorld(_selectedRoute[i]);
            DrawCenteredLine(from, to, RouteWidth * 1.25f, new Color(20, 35, 55) * 0.6f);
            DrawCenteredLine(from, to, RouteWidth * 0.65f, new Color(120, 235, 255) * 0.65f);
        }
        if (_selectedExplorer is not null)
            DrawRing(HexLayout.ToWorld(_selectedExplorer), 0.76f, Color.Yellow, 0.95f);
    }

    private void DrawCenteredLine(Vector2 from, Vector2 to, float thickness, Color color)
    {
        Vector2 direction = to - from;
        if (direction == Vector2.Zero) return;
        Vector2 normal = Vector2.Normalize(new Vector2(-direction.Y, direction.X));
        DrawLine(from - normal * (thickness / 2f), to - normal * (thickness / 2f), thickness, color);
    }

    private void DrawPieces()
    {
        if (_snapshot is null) return;

        foreach (var player in _snapshot.Players)
        {
            Color color = PlayerColorToXna(player.Color);
            bool isCurrent = player.Id == _snapshot.CurrentPlayerId;

            foreach (var camp in player.Camps)
            {
                Vector2 position = WorldPosition(camp);
                DrawCamp(position, color, isCurrent);
            }

            foreach (var explorer in player.Explorers)
            {
                if (IsExplorerAnimating(player.Id, explorer)) continue;
                Vector2 position = WorldPosition(explorer);
                DrawExplorer(position, color, isCurrent);
            }
        }

        DrawExplorerAnimations();
    }

    private static readonly Color PieceOutline = new(22, 19, 16);

    private void DrawDisc(Vector2 center, float diameter, Color color)
    {
        _spriteBatch.Draw(
            _circle,
            center,
            sourceRectangle: null,
            color: color,
            rotation: 0f,
            origin: new Vector2(_circle.Width / 2f, _circle.Height / 2f),
            scale: new Vector2(diameter / _circle.Width),
            effects: SpriteEffects.None,
            layerDepth: 0f);
    }

    private void DrawRing(Vector2 center, float diameter, Color color, float opacity)
    {
        _spriteBatch.Draw(
            _ring,
            center,
            sourceRectangle: null,
            color: color * opacity,
            rotation: 0f,
            origin: new Vector2(_ring.Width / 2f, _ring.Height / 2f),
            scale: new Vector2(diameter / _ring.Width),
            effects: SpriteEffects.None,
            layerDepth: 0f);
    }

    private void DrawLine(Vector2 from, Vector2 to, float thickness, Color color)
    {
        Vector2 delta = to - from;
        _spriteBatch.Draw(
            _pixel,
            from,
            sourceRectangle: null,
            color: color,
            rotation: MathF.Atan2(delta.Y, delta.X),
            origin: Vector2.Zero,
            scale: new Vector2(delta.Length(), thickness),
            effects: SpriteEffects.None,
            layerDepth: 0f);
    }

    private void DrawDiamond(Vector2 center, float size, Color color)
    {
        _spriteBatch.Draw(
            _pixel,
            center,
            sourceRectangle: null,
            color: color,
            rotation: MathHelper.PiOver4,
            origin: new Vector2(0.5f, 0.5f),
            scale: new Vector2(size),
            effects: SpriteEffects.None,
            layerDepth: 0f);
    }

    private static readonly Rectangle VictoryPanel = new(600, 375, 720, 330);
    private static readonly Rectangle VictoryMainMenuButtonBounds = new(777, 601, 366, 60);

    private void DrawVictoryOverlay()
    {
        EnsureTutorialTextures();
        _spriteBatch.Draw(_pixel, DesignArea, Color.Black * 0.68f);
        var panel = VictoryPanel;
        DrawSoftBoxShadow(panel, spread: 34, offsetX: 0, offsetY: 14, Color.Black * 0.72f);
        DrawDialogFrameNineSlice(panel, border: 28);
        string winner = _snapshot?.Players.FirstOrDefault(p => p.Id == _snapshot.WinnerPlayerId)?.DisplayName ?? "Неизвестный игрок";
        CenteredLabel("Игра окончена", new Rectangle(panel.X + 58, 415, panel.Width - 116, 55), 44);
        CenteredLabel("Победитель", new Rectangle(panel.X + 58, 481, panel.Width - 116, 30), 24,
            new Color(240, 196, 112));
        CenteredLabel(winner, new Rectangle(panel.X + 68, 514, panel.Width - 136, 68), 33, wrap: true);
        DrawTradeControl("barter-gold", VictoryMainMenuButtonBounds, "В главное меню", 31, true, InteractiveHudMouse);
    }

    private void DrawMessage()
    {
        if (_message is null) return;

        const int panelWidth = 478;
        const int inset = 36;
        const int fontSize = 24;
        const int lineHeight = 31;
        const int padding = 17;
        var lines = WrapText(_message, panelWidth - 2 * inset, _numberFontSystem.GetFont(fontSize * 1.18f));
        int height = 2 * padding + lines.Count * lineHeight;
        var panel = new Rectangle(793, 1060 - height, panelWidth, height);
        EnsureTutorialTextures();
        DrawSoftBoxShadow(panel, spread: 20, offsetX: 0, offsetY: 8, Color.Black * 0.58f);
        DrawDialogFrameNineSlice(panel, border: 20);

        var color = _messageIsError ? new Color(244, 157, 138) : Ivory;
        int y = panel.Y + padding;
        foreach (var line in lines)
        {
            CenteredLabel(line, new Rectangle(panel.X + inset, y, panelWidth - 2 * inset, lineHeight),
                fontSize, color);
            y += lineHeight;
        }
    }

    private void DrawSetupInstructions()
    {
        var game = _snapshot!;
        var setup = game.Setup;
        bool rolling = game.Phase == TurnPhase.SetupRoll;
        var title = rolling ? "Определение очереди" : "Расстановка лагерей";
        var text = rolling
            ? CanRollSetupDice ? "Бросьте кубики для определения очереди" : "Ожидаем броски игроков"
            : game.IsMyTurn
                ? $"Выберите стартовый узел · Лагеря {game.You?.Camps.Count ?? 0}/{GameConstants.InitialCampsCount}"
                : $"Ожидайте ход игрока {game.CurrentPlayer?.DisplayName ?? "…"}";

        const int inset = 80;
        const int panelWidth = 740;
        const int textWidth = panelWidth - 2 * inset;
        const int lineHeight = 28;
        var details = new List<string>();
        if (setup is not null)
        {
            var entries = rolling
                ? game.Players.Select(player =>
                    $"{player.DisplayName}: {(setup.Rolls.TryGetValue(player.Id, out int roll) ? roll.ToString() : "…")}" +
                    (setup.PlayersToRoll.Contains(player.Id) && setup.Rolls.ContainsKey(player.Id) ? " (переброс)" : ""))
                : setup.Order.Select((id, index) =>
                {
                    var name = game.Players.FirstOrDefault(player => player.Id == id)?.DisplayName ?? "…";
                    return setup.Rolls.TryGetValue(id, out int roll)
                        ? $"{index + 1}. {name} ({roll})"
                        : $"{index + 1}. {name}";
                });
            details = WrapText(string.Join("  ·  ", entries), textWidth, _numberFontSystem.GetFont(22 * 1.18f));
        }

        int height = 110 + details.Count * lineHeight;
        var bounds = new Rectangle(708, 1060 - height, panelWidth, height);
        Art("dock", bounds);
        var muted = new Color(221, 207, 180);
        CenteredLabel(title, new Rectangle(bounds.X + inset, bounds.Y + 22, textWidth, 34), 30);
        CenteredLabel(text, new Rectangle(bounds.X + inset, bounds.Y + 57, textWidth, 30), 22, muted);
        for (int i = 0; i < details.Count; i++)
            CenteredLabel(details[i], new Rectangle(bounds.X + inset, bounds.Y + 88 + i * lineHeight, textWidth, lineHeight), 22, muted);
    }

    private static List<string> WrapText(string text, float maxWidth, SpriteFontBase font)
    {
        var lines = new List<string>();
        var current = string.Empty;

        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            string candidate = current.Length == 0 ? word : current + " " + word;
            if (current.Length > 0 && font.MeasureString(candidate).X > maxWidth)
            {
                lines.Add(current);
                current = word;
            }
            else
            {
                current = candidate;
            }
        }

        if (current.Length > 0)
            lines.Add(current);

        return lines;
    }

    private static string ResourceName(ResourceType resource) => resource switch
    {
        ResourceType.Meat => "Мясо",
        ResourceType.Bone => "Кость",
        ResourceType.Flint => "Кремень",
        ResourceType.Hides => "Шкуры",
        _ => resource.ToString(),
    };

    // В фазах броска и торговли та же кнопка двигает фазу, а не передаёт ход.
    private string EndTurnLabel => _snapshot?.Phase switch
    {
        TurnPhase.Roll => "Дальше · торговля",
        TurnPhase.Trade => "Дальше · действия",
        _ => "Завершить ход",
    };

    private void DrawButton(Rectangle bounds, string text, bool enabled, bool hovered)
    {
        DrawPaintedButton(bounds, text, enabled, hovered);
    }

    private static string PhaseName(TurnPhase phase) => phase switch
    {
        TurnPhase.Roll => "бросок",
        TurnPhase.Trade => "торговля",
        TurnPhase.Actions => "действия",
        _ => phase.ToString(),
    };

    private Texture2D CreateCircleTexture(int size)
    {
        var texture = new Texture2D(_graphicsDevice, size, size);
        var pixels = new Color[size * size];
        float radius = size / 2f - 1f;
        var center = new Vector2(size / 2f, size / 2f);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float distance = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), center);
                float alpha = MathHelper.Clamp(radius - distance + 1f, 0f, 1f);
                // SpriteBatch's default AlphaBlend expects premultiplied alpha.
                pixels[y * size + x] = new Color(alpha, alpha, alpha, alpha);
            }
        }

        texture.SetData(pixels);
        return texture;
    }

    private Texture2D CreateRingTexture(int size)
    {
        var texture = new Texture2D(_graphicsDevice, size, size);
        var pixels = new Color[size * size];
        float outerRadius = size / 2f - 2f;
        float innerRadius = outerRadius - size * 0.085f;
        var center = new Vector2(size / 2f, size / 2f);

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float distance = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), center);
                float edgeDistance = MathF.Min(outerRadius - distance, distance - innerRadius);
                float alpha = MathHelper.Clamp(edgeDistance + 1f, 0f, 1f);
                pixels[y * size + x] = new Color(alpha, alpha, alpha, alpha);
            }
        }

        texture.SetData(pixels);
        return texture;
    }

    private static Vector2 WorldPosition(CoordDto coord) =>
        HexLayout.ToWorld(new AxialCoords(coord.Q, coord.R));

    private static Color PlayerColorToXna(PlayerColor color) => color switch
    {
        PlayerColor.Red => new Color(214, 69, 65),
        PlayerColor.Blue => new Color(66, 122, 214),
        PlayerColor.White => new Color(96, 153, 78),
        PlayerColor.Orange => new Color(240, 190, 62),
        _ => Color.Magenta,
    };

    private static Color TerrainColor(TerrainType terrain) => terrain switch
    {
        TerrainType.Hills => new Color(215, 130, 50),
        TerrainType.Plains => new Color(175, 185, 70),
        TerrainType.Mountains => new Color(160, 165, 170),
        TerrainType.Forest => new Color(40, 120, 50),
        _ => Color.Magenta,
    };

    private static Color TribeColor(Tribe tribe) => tribe switch
    {
        Tribe.Indo_Europeans => Color.White,
        Tribe.Asians => Color.Gold,
        Tribe.Austronesians => Color.Brown,
        Tribe.Americans => Color.HotPink,
        _ => Color.Magenta,
    };

    private static Color TribeSecondaryColor(Tribe tribe) => tribe switch
    {
        Tribe.Indo_Europeans => Color.White,
        Tribe.Asians => Color.Gold,
        Tribe.Austronesians => Color.Black,
        Tribe.Americans => Color.HotPink,
        _ => Color.Magenta,
    };
}
