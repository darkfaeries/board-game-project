using FontStashSharp;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using System;
using System.Collections.Generic;
using System.Linq;

namespace GameClient;

public partial class MapScreen
{
    private enum TutorialScenario
    {
        Overview,
        Setup,
        TurnAndMenu,
        PlayerDetails,
        ResourcesAndStatus,
        RollPhase,
        DiscardSeven,
        TradePlayer,
        IncomingTrade,
        TradeBank,
        ProgressAndTip,
        ExploreMenu,
        CreateExplorer,
        MoveExplorer,
        ExplorationTokens,
        TribeTokens,
        ConvertToCamp,
        EndTurn,
        LeadershipAndPoints,
        Victory,
    }

    private sealed record TutorialStep(
        string Stage,
        string Title,
        string Description,
        TutorialScenario Scenario,
        Func<Rectangle> HighlightBounds,
        Point CardAnchor,
        bool AnchorFromBottom = false,
        int CardWidth = 524);

    public bool IsTutorialActive => _tutorialActive;
    public event Action? TutorialFinished;

    private static readonly Guid TutorialYouId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid TutorialBlueId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid TutorialGreenId = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid TutorialTradeId = Guid.Parse("44444444-4444-4444-4444-444444444444");

    private bool _tutorialActive;
    private int _tutorialStepIndex;
    private float _tutorialTime;
    private float _tutorialStepElapsed;
    private float _tutorialAnimCooldown;
    private float _tutorialProductionCooldown;
    private float _tutorialFade = 1f;
    private bool _tutorialLayoutSnapped;
    private Vector4 _animSpot; // Left, Top, Right, Bottom
    private Vector2 _animCardPos;

    private Texture2D? _softShadowTex;
    private Texture2D? _softEdgeTex;

    private GameSnapshot? _tutorialSnapshot;
    private GameSnapshot? _savedLiveSnapshot;
    private HashSet<AxialCoords>? _savedCollectedTribeNodes;
    private HashSet<Path>? _savedCollectedExplorationPaths;
    private KeyboardState _prevTutorialKeyboard;
    private bool _tutorialKeyboardInitialized;

    private List<AxialCoords> _tutorialMoveRoute = new();
    private AxialCoords? _tutorialTribeCampNode;
    private AxialCoords? _tutorialHoveredStartNode;

    private Rectangle _tutorialPrevButton;
    private Rectangle _tutorialNextButton;
    private Rectangle _tutorialExitButton;

    private TutorialStep[]? _tutorialSteps;

    private int TutorialPlayerDetailsIndex =>
        _tutorialActive && TutorialSteps[_tutorialStepIndex].Scenario == TutorialScenario.PlayerDetails ? 1 : -1;

    private int TutorialProgressTipIndex =>
        _tutorialActive && TutorialSteps[_tutorialStepIndex].Scenario == TutorialScenario.ProgressAndTip ? 0 : -1;

    private TutorialStep[] TutorialSteps => _tutorialSteps ??= new[]
    {
        new TutorialStep(
            Stage: "Введение",
            Title: "Игровое поле и цель игры",
            Description:
                "Цель партии — первым набрать 10 победных очков.\n" +
                "• Гексы с числами приносят ресурсы соседним лагерям: холмы — мясо, равнины — кость, горы — кремень, лес — шкуры.\n" +
                "• Круглые жетоны с шалашом — лагеря, ромбы со следом — исследователи (фигуры активного игрока подсвечены золотым сиянием).\n" +
                "• Золотые фишки на тропах — жетоны исследования, а цветные метки на узлах — жетоны племён.",
            Scenario: TutorialScenario.Overview,
            HighlightBounds: () => InflateClamped(MapArea, 4),
            CardAnchor: new Point(1388, 195)),

        new TutorialStep(
            Stage: "Стадия 1 · Подготовка",
            Title: "Начальная расстановка лагерей",
            Description:
                "Партия начинается с расстановки лагерей в Африке:\n" +
                "• Каждый игрок по очереди ставит 3 начальных лагеря на подсвеченные стартовые узлы (порядок ходов идёт «змейкой»).\n" +
                "• На старте каждый получает 1 мясо, после чего начинается первый раунд.",
            Scenario: TutorialScenario.Setup,
            HighlightBounds: () => new Rectangle(107, 144, 1345, 920),
            CardAnchor: new Point(1466, 200),
            CardWidth: 440),

        new TutorialStep(
            Stage: "Интерфейс",
            Title: "Панель хода и кнопка «Меню»",
            Description:
                "Слева вверху отображается, чей сейчас ход и какой идёт раунд (при наведении на панель видны ваше имя и код комнаты).\n" +
                "Кнопка «Меню» в правом верхнем углу возвращает в главное меню, не выходя из активной сетевой партии.",
            Scenario: TutorialScenario.TurnAndMenu,
            HighlightBounds: () => new Rectangle(18, 14, 458, 96),
            CardAnchor: new Point(28, 134)),

        new TutorialStep(
            Stage: "Интерфейс",
            Title: "Игроки и подробности о племени",
            Description:
                "Верхние карточки показывают победные очки всех участников; карточка активного игрока подсвечена золотым сиянием.\n" +
                "Во время игры наведите курсор на любую карточку, чтобы раскрыть такую панель с ресурсами, количеством лагерей, исследователей и собранных племён соперника.",
            Scenario: TutorialScenario.PlayerDetails,
            HighlightBounds: () => new Rectangle(494, 8, 868, 330),
            CardAnchor: new Point(666, 360)),

        new TutorialStep(
            Stage: "Интерфейс",
            Title: "Ресурсы и подсветка местности",
            Description:
                "Внизу слева находятся ваши ресурсы: мясо, кость, кремень и шкуры.\n" +
                "• Наведите курсор на любой ресурс — на карте золотым контуром подсветятся все гексы, которые его производят, и появится подсказка местности.\n" +
                "• Справа от ресурсов отображаются текущая фаза хода и результат броска кубиков.",
            Scenario: TutorialScenario.ResourcesAndStatus,
            HighlightBounds: () => new Rectangle(22, 144, 1412, 924),
            CardAnchor: new Point(1466, 190),
            CardWidth: 440),

        new TutorialStep(
            Stage: "Стадия 2 · Фаза броска",
            Title: "Бросок кубиков и добыча",
            Description:
                "Каждый ход состоит из 3 фаз: бросок, торговля и действия.\n" +
                "• В начале хода нажмите «Бросить кубики»: все гексы с выпавшим числом вспыхнут золотом, а каждый соседний лагерь принесёт владельцу 1 ресурс этой местности.\n" +
                "• Добытые ресурсы наглядно перелетают от ваших лагерей прямо в панель запаса внизу.",
            Scenario: TutorialScenario.RollPhase,
            HighlightBounds: () => InflateClamped(EndTurnButton, 8),
            CardAnchor: new Point(944, 1044),
            AnchorFromBottom: true),

        new TutorialStep(
            Stage: "Правило семёрки",
            Title: "Сброс лишних ресурсов",
            Description:
                "Если на кубиках выпадает 7, ресурсы в этот ход не добываются.\n" +
                "Каждый игрок, у которого на руках больше 7 карт ресурсов, обязан сбросить половину (с округлением вниз) в этом окне; остальные игроки ждут завершения сброса.",
            Scenario: TutorialScenario.DiscardSeven,
            HighlightBounds: () => InflateClamped(DiscardPanel, 8),
            CardAnchor: new Point(1166, 275)),

        new TutorialStep(
            Stage: "Стадия 3 · Фаза торговли",
            Title: "Обмен с игроком",
            Description:
                "В фазу торговли нажмите кнопку «Обмен».\n" +
                "Во вкладке «С игроком» выберите соперника, укажите ресурсы в колонках «Отдаю» и «Прошу» (нельзя менять ресурс на такой же) и отправьте предложение.",
            Scenario: TutorialScenario.TradePlayer,
            HighlightBounds: () => InflateClamped(TradeRect(0, 0, 1254, 1254), 8),
            CardAnchor: new Point(1192, 260)),

        new TutorialStep(
            Stage: "Стадия 3 · Фаза торговли",
            Title: "Входящее предложение обмена",
            Description:
                "Когда другой игрок предлагает вам сделку, открывается такое окно.\n" +
                "Проверьте, какие ресурсы вы получаете и какие отдаёте, затем нажмите «Принять» (если ресурсов достаточно) или «Отклонить».",
            Scenario: TutorialScenario.IncomingTrade,
            HighlightBounds: () => InflateClamped(IncomingTradePanel, 8),
            CardAnchor: new Point(1192, 275)),

        new TutorialStep(
            Stage: "Стадия 3 · Фаза торговли",
            Title: "Обмен с банком (3 к 1)",
            Description:
                "Если соперники не готовы меняться, откройте вкладку «С банком».\n" +
                "Отдайте 3 разных вида ресурсов в колонке «Отдаю», выберите 1 нужный ресурс справа и нажмите «Обменять».",
            Scenario: TutorialScenario.TradeBank,
            HighlightBounds: () => InflateClamped(TradeRect(0, 0, 1254, 1254), 8),
            CardAnchor: new Point(1192, 260)),

        new TutorialStep(
            Stage: "Стадия 4 · Ветки развития",
            Title: "Развитие племени (4 ветки)",
            Description:
                "В фазу действий развивайте 4 ветки от 0 до 5 уровня кнопкой «+» (наведение показывает цену уровня):\n" +
                "• Пища — увеличивает дальность хода исследователя (2 + уровень шагов за 1 мясо).\n" +
                "• Охота — развивает племя для борьбы с опасностями.\n" +
                "• Жилище и Одежда — открывают проход по сложным путям исследования.\n" +
                "• Максимальный 5-й уровень любой ветки даёт +1 победное очко (до +4 ПО за все ветки).",
            Scenario: TutorialScenario.ProgressAndTip,
            HighlightBounds: () => new Rectangle(1018, 136, 858, 464),
            CardAnchor: new Point(452, 165),
            CardWidth: 540),

        new TutorialStep(
            Stage: "Стадия 4 · Фаза действий",
            Title: "Меню «Исследовать»",
            Description:
                "Кнопка «Исследовать» открывает два действия с исследователями:\n" +
                "• «Создать исследователя» — выставить нового исследователя рядом со своим лагерем.\n" +
                "• «Переместить» — проложить маршрут и отправить исследователя по карте.",
            Scenario: TutorialScenario.ExploreMenu,
            HighlightBounds: () => new Rectangle(1172, 602, 699, 156),
            CardAnchor: new Point(620, 485)),

        new TutorialStep(
            Stage: "Стадия 4 · Фаза действий",
            Title: "Постановка исследователя",
            Description:
                "После выбора «Создать исследователя» кликните на любой свободный узел рядом с вашим лагерем — подходящие узлы подсвечиваются зелёным.\n" +
                "• Цена: 1 мясо и 1 шкуры.\n" +
                "• Одновременно у игрока может быть максимум 2 исследователя.",
            Scenario: TutorialScenario.CreateExplorer,
            HighlightBounds: () => InflateClamped(MapArea, 4),
            CardAnchor: new Point(1388, 225)),

        new TutorialStep(
            Stage: "Стадия 4 · Фаза действий",
            Title: "Перемещение исследователя",
            Description:
                "Выберите своего исследователя, кликайте по соседним свободным узлам для прокладки маршрута и нажмите «Переместить».\n" +
                "• Цена: 1 мясо за каждые (2 + уровень Пищи) шагов.\n" +
                "• Для прохода по путям исследования с суровым климатом нужны соответствующие уровни Одежды и Жилища.",
            Scenario: TutorialScenario.MoveExplorer,
            HighlightBounds: () => InflateClamped(MapArea, 4),
            CardAnchor: new Point(1388, 210)),

        new TutorialStep(
            Stage: "Стадия 4 · Исследование",
            Title: "Жетоны исследования и адаптации",
            Description:
                "Подсвеченные золотые фишки на тропах — жетоны исследования. Первый исследователь, прошедший по пути, забирает жетон и запускает одно из трёх событий:\n" +
                "• Жетон адаптации — сразу даёт +1 победное очко.\n" +
                "• Опустынивание — вы выбираете гекс указанной местности в Африке, и он перестаёт приносить ресурсы.\n" +
                "• Жетон врага — вы переставляете неандертальца (в Евразии) или тигра (в Америке) и забираете случайный ресурс у соседа.",
            Scenario: TutorialScenario.ExplorationTokens,
            HighlightBounds: () => InflateClamped(MapArea, 4),
            CardAnchor: new Point(1388, 175)),

        new TutorialStep(
            Stage: "Стадия 4 · Племена",
            Title: "Что такое собранное племя",
            Description:
                "Подсвеченные цветные метки за пределами Африки — жетоны племён (индоевропейцы, азиаты, австронезийцы и американцы; в партии на 3 игроков активны узлы с треугольником).\n" +
                "Когда ваш исследователь приходит на такой узел и строит там лагерь, вы забираете этот жетон — это и называется «собранным племенем».\n" +
                "• Каждое собранное племя приносит +1 победное очко.",
            Scenario: TutorialScenario.TribeTokens,
            HighlightBounds: () => InflateClamped(MapArea, 4),
            CardAnchor: new Point(1388, 195)),

        new TutorialStep(
            Stage: "Стадия 4 · Фаза действий",
            Title: "Постройка лагеря у племени",
            Description:
                "Когда исследователь стоит на узле с жетоном племени, нажмите «Лагерь» и выберите этого исследователя (подсветится зелёным).\n" +
                "• Цена: 1 шкуры, 1 кость и 1 кремень.\n" +
                "• Исследователь превращается в постоянный лагерь: вы собираете племя (+1 ПО) и начинаете получать ресурсы с соседних гексов.",
            Scenario: TutorialScenario.ConvertToCamp,
            HighlightBounds: () => InflateClamped(MapArea, 4),
            CardAnchor: new Point(1388, 215)),

        new TutorialStep(
            Stage: "Завершение хода",
            Title: "Смена фаз и передача хода",
            Description:
                "Эта янтарная кнопка последовательно проводит вас по всему ходу:\n" +
                "«Бросить кубики» — «Дальше · торговля» — «Дальше · действия» — «Завершить ход».\n" +
                "После завершения ход переходит к следующему игроку.",
            Scenario: TutorialScenario.EndTurn,
            HighlightBounds: () => InflateClamped(EndTurnButton, 8),
            CardAnchor: new Point(944, 1044),
            AnchorFromBottom: true),

        new TutorialStep(
            Stage: "Победные очки",
            Title: "Карты лидерства (+2 ПО)",
            Description:
                "Кроме лагерей, развития и адаптации, в партии есть переходящие карты лидерства — каждая даёт +2 победных очка:\n" +
                "• Карта исследования (+2 ПО) — выдаётся игроку, который первым собрал минимум 2 жетона исследования (золотые фишки) и удерживает лидерство по их числу.\n" +
                "• Карта экспансии (+2 ПО) — бонус лидеру по расширению владений.\n" +
                "• Если соперник обгонит вас по показателю, карта и её +2 очка перейдут к нему.",
            Scenario: TutorialScenario.LeadershipAndPoints,
            HighlightBounds: () => new Rectangle(494, 8, 868, 104),
            CardAnchor: new Point(650, 134),
            CardWidth: 556),

        new TutorialStep(
            Stage: "Стадия 5 · Финал партии",
            Title: "Экран победы и подсчёт очков",
            Description:
                "Партия завершается, как только один из игроков набирает 10 победных очков:\n" +
                "• +1 ПО за каждое собранное племя (новый лагерь на жетоне племени).\n" +
                "• +1 ПО за каждую ветку развития 5-го уровня.\n" +
                "• +1 ПО за каждый жетон адаптации.\n" +
                "• +2 ПО за каждую карту лидерства.\n" +
                "Обучение завершено — удачной игры!",
            Scenario: TutorialScenario.Victory,
            HighlightBounds: () => InflateClamped(VictoryPanel, 8),
            CardAnchor: new Point(1356, 200)),
    };

    private void EnsureTutorialTextures()
    {
        if (_softShadowTex is null)
            _softShadowTex = CreateSoftShadowTexture(96, 32);
        if (_softEdgeTex is null)
            _softEdgeTex = CreateSoftEdgeTexture(64);
    }

    private void DisposeTutorialTextures()
    {
        _softShadowTex?.Dispose();
        _softShadowTex = null;
        _softEdgeTex?.Dispose();
        _softEdgeTex = null;
    }

    private Texture2D CreateSoftShadowTexture(int size, int radius)
    {
        var tex = new Texture2D(_graphicsDevice, size, size);
        var pixels = new Color[size * size];
        float minInner = radius;
        float maxInner = size - radius;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float px = x + 0.5f;
                float py = y + 0.5f;
                float dx = MathF.Max(0f, MathF.Max(minInner - px, px - maxInner));
                float dy = MathF.Max(0f, MathF.Max(minInner - py, py - maxInner));
                float dist = MathF.Sqrt(dx * dx + dy * dy) / radius;
                float t = MathHelper.Clamp(1f - dist, 0f, 1f);
                float alpha = t * t * t;
                pixels[y * size + x] = new Color(alpha, alpha, alpha, alpha);
            }
        }

        tex.SetData(pixels);
        return tex;
    }

    private Texture2D CreateSoftEdgeTexture(int width)
    {
        var tex = new Texture2D(_graphicsDevice, width, 1);
        var pixels = new Color[width];

        for (int x = 0; x < width; x++)
        {
            float t = 1f - (x + 0.5f) / width;
            float alpha = t * t;
            pixels[x] = new Color(alpha, alpha, alpha, alpha);
        }

        tex.SetData(pixels);
        return tex;
    }

    public void StartTutorial()
    {
        if (!_tutorialActive)
        {
            _savedLiveSnapshot = _snapshot;
            _savedCollectedTribeNodes = new HashSet<AxialCoords>(_collectedTribeNodes);
            _savedCollectedExplorationPaths = new HashSet<Path>(_collectedExplorationPaths);
        }

        _tutorialActive = true;
        _tutorialStepIndex = 0;
        _tutorialTime = 0f;
        _tutorialStepElapsed = 0f;
        _tutorialAnimCooldown = 0f;
        _tutorialProductionCooldown = 0f;
        _tutorialFade = 0f;
        _tutorialLayoutSnapped = false;
        _tutorialKeyboardInitialized = false;
        _message = null;
        _messageSeconds = 0f;
        _tradeOpen = false;
        _exploreOpen = false;
        _boardActionMode = BoardActionMode.None;
        _selectedExplorer = null;
        _selectedRoute.Clear();
        _tradeOffer.Clear();
        _tradeRequest.Clear();
        _discardSelection.Clear();
        _collectedTribeNodes.Clear();
        _collectedExplorationPaths.Clear();
        _explorerAnimations.Clear();
        ResetResourceHighlight();
        ResetResourceAnimations();
        _tribeCounterPlayerCount = null;
        Busy = false;

        _tutorialSnapshot = BuildBaseTutorialSnapshot();
        ApplySnapshot(_tutorialSnapshot);
        ApplyTutorialScenario();
        ResetPointerInput();
    }

    public void StopTutorial()
    {
        if (!_tutorialActive) return;

        _tutorialActive = false;
        _exploreOpen = false;
        _tradeOpen = false;
        _boardActionMode = BoardActionMode.None;
        _selectedExplorer = null;
        _selectedRoute.Clear();
        _tradeOffer.Clear();
        _tradeRequest.Clear();
        _discardSelection.Clear();
        _explorerAnimations.Clear();
        ResetResourceHighlight();
        ResetResourceAnimations();
        _message = null;
        _messageSeconds = 0f;
        _tutorialSnapshot = null;
        _tutorialKeyboardInitialized = false;
        _tutorialLayoutSnapped = false;

        _collectedTribeNodes.Clear();
        if (_savedCollectedTribeNodes is not null)
        {
            foreach (var coord in _savedCollectedTribeNodes)
                _collectedTribeNodes.Add(coord);
        }
        _savedCollectedTribeNodes = null;

        _collectedExplorationPaths.Clear();
        if (_savedCollectedExplorationPaths is not null)
        {
            foreach (var path in _savedCollectedExplorationPaths)
                _collectedExplorationPaths.Add(path);
        }
        _savedCollectedExplorationPaths = null;
        _tribeCounterPlayerCount = null;

        if (_savedLiveSnapshot is { } live)
        {
            _savedLiveSnapshot = null;
            ApplySnapshot(live);
        }
        else
        {
            _snapshot = null;
            if (_board is not null)
            {
                foreach (var node in _board.Nodes.Values)
                    node.HasTribeCounter = false;
                RebuildNodeMesh();
            }
        }

        ResetPointerInput();
    }

    private void UpdateTutorial(GameTime gameTime, bool windowActive)
    {
        float dt = MathF.Min((float)gameTime.ElapsedGameTime.TotalSeconds, 0.05f);
        _tutorialTime += dt;
        _tutorialStepElapsed += dt;
        _tutorialFade = MathF.Min(1f, _tutorialFade + dt * 5.8f);

        var step = TutorialSteps[_tutorialStepIndex];
        var targetSpot = ClampToDesignArea(step.HighlightBounds());
        var targetVec = new Vector4(targetSpot.Left, targetSpot.Top, targetSpot.Right, targetSpot.Bottom);
        var targetCard = ComputeTutorialCardRect(step);
        var targetPos = new Vector2(targetCard.X, targetCard.Y);

        if (!_tutorialLayoutSnapped)
        {
            _animSpot = targetVec;
            _animCardPos = targetPos;
            _tutorialLayoutSnapped = true;
        }
        else
        {
            float ease = 1f - MathF.Exp(-dt * 12f);
            _animSpot = Vector4.Lerp(_animSpot, targetVec, ease);
            _animCardPos = Vector2.Lerp(_animCardPos, targetPos, ease);
        }

        // Interactive & auto-cycling terrain highlight showcase on the Resources step.
        if (step.Scenario == TutorialScenario.ResourcesAndStatus)
        {
            Point? pointer = windowActive ? HudMouse : null;
            bool userHoveringResource = pointer is { } p &&
                Enumerable.Range(0, Resources.Length).Any(i => ResourceSlotBounds(i).Contains(p));
            if (userHoveringResource)
            {
                UpdateResourceHighlight(dt, pointer);
            }
            else
            {
                int showcaseIndex = ((int)(_tutorialStepElapsed / 2.4f)) % Resources.Length;
                UpdateResourceHighlight(dt, ResourceSlotBounds(showcaseIndex).Center);
            }
        }
        else if (_resourceHighlightAlpha > 0f || _hoveredResource is not null)
        {
            ResetResourceHighlight();
        }

        // Loop a subtle live resource-production animation on the RollPhase step.
        if (step.Scenario == TutorialScenario.RollPhase && _productionTiles.Count == 0 && _productionIcons.Count == 0)
        {
            _tutorialProductionCooldown -= dt;
            if (_tutorialProductionCooldown <= 0f)
            {
                TriggerTutorialResourceProduction();
                _tutorialProductionCooldown = 1.6f;
            }
        }

        if (step.Scenario == TutorialScenario.MoveExplorer &&
            _tutorialMoveRoute.Count >= 2 && _explorerAnimations.Count == 0)
        {
            _tutorialAnimCooldown -= dt;
            if (_tutorialAnimCooldown <= 0f)
            {
                _explorerAnimations.Add(new ExplorerAnimation(TutorialYouId, _tutorialMoveRoute));
                _tutorialAnimCooldown = 1.4f;
            }
        }

        if (windowActive)
        {
            var keyboard = Keyboard.GetState();
            if (!_tutorialKeyboardInitialized)
            {
                _prevTutorialKeyboard = keyboard;
                _tutorialKeyboardInitialized = true;
            }
            else
            {
                bool Pressed(Keys key) => keyboard.IsKeyDown(key) && !_prevTutorialKeyboard.IsKeyDown(key);

                if (Pressed(Keys.Escape))
                {
                    TutorialFinished?.Invoke();
                    return;
                }
                if (Pressed(Keys.Right) || Pressed(Keys.Enter) || Pressed(Keys.Space))
                {
                    AdvanceTutorialStep();
                    _prevTutorialKeyboard = keyboard;
                    return;
                }
                if (Pressed(Keys.Left) || Pressed(Keys.Back))
                {
                    PreviousTutorialStep();
                    _prevTutorialKeyboard = keyboard;
                    return;
                }

                _prevTutorialKeyboard = keyboard;
            }
        }
        else
        {
            _tutorialKeyboardInitialized = false;
        }

        UpdatePointerInput(windowActive ? HudMouse : null, Mouse.GetState().LeftButton == ButtonState.Pressed);
    }

    private void HandleTutorialClick(Point point)
    {
        if (_tutorialExitButton.Contains(point))
        {
            TutorialFinished?.Invoke();
            return;
        }

        if (_tutorialNextButton.Contains(point))
        {
            AdvanceTutorialStep();
            return;
        }

        if (_tutorialStepIndex > 0 && _tutorialPrevButton.Contains(point))
        {
            PreviousTutorialStep();
        }
    }

    private void AdvanceTutorialStep()
    {
        if (_tutorialStepIndex + 1 < TutorialSteps.Length)
        {
            _tutorialStepIndex++;
            _tutorialFade = 0f;
            ApplyTutorialScenario();
        }
        else
        {
            TutorialFinished?.Invoke();
        }
    }

    private void PreviousTutorialStep()
    {
        if (_tutorialStepIndex > 0)
        {
            _tutorialStepIndex--;
            _tutorialFade = 0f;
            ApplyTutorialScenario();
        }
    }

    private void ApplyTutorialScenario()
    {
        if (_tutorialSnapshot is null) return;

        var scenario = TutorialSteps[_tutorialStepIndex].Scenario;

        _exploreOpen = false;
        _tradeOpen = false;
        _boardActionMode = BoardActionMode.None;
        _selectedExplorer = null;
        _selectedRoute.Clear();
        _tradeOffer.Clear();
        _tradeRequest.Clear();
        _discardSelection.Clear();
        _explorerAnimations.Clear();
        _collectedExplorationPaths.Clear();
        ResetResourceHighlight();
        ResetResourceAnimations();
        _message = null;
        _messageSeconds = 0f;
        _tutorialStepElapsed = 0f;
        _tutorialAnimCooldown = 0.6f;
        _tutorialProductionCooldown = 0.4f;

        var snapshot = _tutorialSnapshot;
        var you = snapshot.You!;
        var blue = snapshot.Players[1];

        snapshot.Status = GameStatus.Playing;
        snapshot.Phase = TurnPhase.Actions;
        snapshot.RollUsed = true;
        snapshot.TurnNumber = 4;
        snapshot.LastRoll = 8;
        snapshot.WinnerPlayerId = null;
        snapshot.PendingTrade = null;
        foreach (var player in snapshot.Players)
            player.DiscardResourcesRequired = null;

        you.VictoryPoints = 4;
        you.Resources[ResourceType.Meat] = 3;
        you.Resources[ResourceType.Bone] = 2;
        you.Resources[ResourceType.Flint] = 2;
        you.Resources[ResourceType.Hides] = 2;

        PopulateTutorialPieces(snapshot, setupStage: scenario == TutorialScenario.Setup);

        switch (scenario)
        {
            case TutorialScenario.Setup:
                snapshot.Status = GameStatus.Setup;
                snapshot.Phase = TurnPhase.Actions;
                snapshot.TurnNumber = null;
                snapshot.LastRoll = null;
                you.Resources[ResourceType.Meat] = 1;
                you.Resources[ResourceType.Bone] = 0;
                you.Resources[ResourceType.Flint] = 0;
                you.Resources[ResourceType.Hides] = 0;
                you.VictoryPoints = 0;
                break;

            case TutorialScenario.RollPhase:
                snapshot.Phase = TurnPhase.Roll;
                snapshot.RollUsed = false;
                snapshot.LastRoll = null;
                break;

            case TutorialScenario.DiscardSeven:
                snapshot.Phase = TurnPhase.Roll;
                snapshot.RollUsed = true;
                snapshot.LastRoll = 7;
                you.Resources[ResourceType.Meat] = 3;
                you.Resources[ResourceType.Bone] = 2;
                you.Resources[ResourceType.Flint] = 2;
                you.Resources[ResourceType.Hides] = 2;
                you.DiscardResourcesRequired = 4;
                _discardSelection[ResourceType.Meat] = 1;
                _discardSelection[ResourceType.Bone] = 1;
                break;

            case TutorialScenario.TradePlayer:
                snapshot.Phase = TurnPhase.Trade;
                _tradeOpen = true;
                _tradeMode = TradeMode.Player;
                _tradeTargetId = blue.Id;
                _tradeOffer[ResourceType.Meat] = 1;
                _tradeRequest[ResourceType.Flint] = 1;
                break;

            case TutorialScenario.IncomingTrade:
                snapshot.Phase = TurnPhase.Trade;
                snapshot.PendingTrade = new PendingTradeSnapshot(
                    TutorialTradeId,
                    blue.Id,
                    you.Id,
                    new Dictionary<ResourceType, int> { [ResourceType.Bone] = 1 },
                    new Dictionary<ResourceType, int> { [ResourceType.Meat] = 1 });
                break;

            case TutorialScenario.TradeBank:
                snapshot.Phase = TurnPhase.Trade;
                _tradeOpen = true;
                _tradeMode = TradeMode.Bank;
                _tradeOffer[ResourceType.Meat] = 1;
                _tradeOffer[ResourceType.Bone] = 1;
                _tradeOffer[ResourceType.Hides] = 1;
                _bankResourceToGet = ResourceType.Flint;
                break;

            case TutorialScenario.ExploreMenu:
                snapshot.Phase = TurnPhase.Actions;
                _exploreOpen = true;
                break;

            case TutorialScenario.CreateExplorer:
                snapshot.Phase = TurnPhase.Actions;
                _boardActionMode = BoardActionMode.CreateExplorer;
                ShowMessage("Нажмите на свободный узел рядом с вашим лагерем.", isError: false);
                break;

            case TutorialScenario.MoveExplorer:
                snapshot.Phase = TurnPhase.Actions;
                _boardActionMode = BoardActionMode.MoveExplorer;
                if (_tutorialMoveRoute.Count >= 2)
                {
                    you.Explorers.Clear();
                    you.Explorers.Add(new CoordDto { Q = _tutorialMoveRoute[0].q, R = _tutorialMoveRoute[0].r });
                    _selectedExplorer = _tutorialMoveRoute[0];
                    _selectedRoute.AddRange(_tutorialMoveRoute);
                    ShowMessage($"Шагов в маршруте: {_selectedRoute.Count - 1}. Нажмите «Переместить».", isError: false);
                }
                break;

            case TutorialScenario.ConvertToCamp:
                snapshot.Phase = TurnPhase.Actions;
                _boardActionMode = BoardActionMode.ConvertToCamp;
                if (_tutorialTribeCampNode is { } tribeNode)
                {
                    you.Explorers.Clear();
                    you.Explorers.Add(new CoordDto { Q = tribeNode.q, R = tribeNode.r });
                    ShowMessage("Нажмите на своего исследователя у племени.", isError: false);
                }
                break;

            case TutorialScenario.LeadershipAndPoints:
                snapshot.Phase = TurnPhase.Actions;
                you.VictoryPoints = 8;
                break;

            case TutorialScenario.Victory:
                snapshot.Phase = TurnPhase.Actions;
                you.VictoryPoints = GameConstants.VictoryPointsToWin;
                snapshot.WinnerPlayerId = you.Id;
                break;
        }

        // Sync displayed HUD resource counters with the scenario's inventory.
        ApplyResourceProductionSnapshot(snapshot);
    }

    private void TriggerTutorialResourceProduction()
    {
        if (_board is null || _tutorialSnapshot?.You is not { } you || you.Camps.Count == 0) return;

        // Find a real numbered hex adjacent to one of our demo camps so the production preview is authentic.
        Hex? featuredHex = null;
        CoordDto? featuredCamp = null;
        foreach (var camp in you.Camps)
        {
            var campCoords = camp.ToCoords();
            foreach (var neighbor in campCoords.HexGetNeighbors())
            {
                if (_board.Hexes.TryGetValue(neighbor, out var hex) &&
                    hex.NumberToken > 0 && hex.NumberToken != 7 && !hex.IsDesertified)
                {
                    featuredHex = hex;
                    featuredCamp = camp;
                    break;
                }
            }
            if (featuredHex is not null) break;
        }
        if (featuredHex is null || featuredCamp is null) return;

        int diceRoll = featuredHex.NumberToken;
        var matchingHexes = _board.Hexes.Values
            .Where(h => h.NumberToken == diceRoll && !h.IsDesertified)
            .Select(h => new ProductionPosition(h.Coords.q, h.Coords.r))
            .ToArray();

        var resource = featuredHex.GetProducedResource();
        int resourceIndex = Array.FindIndex(Resources, entry => entry.Type == resource);
        if (resourceIndex < 0) return;

        var grants = new[]
        {
            new ResourceProductionGrant(
                new ProductionPosition(featuredHex.Coords.q, featuredHex.Coords.r),
                new ProductionPosition(featuredCamp.Q, featuredCamp.R),
                you.Id,
                resource,
                1)
        };
        var canAnimate = new bool[Resources.Length];
        canAnimate[resourceIndex] = true;
        _displayedResources[resourceIndex] = Math.Max(0, _actualResources[resourceIndex] - 1);

        var production = new ResourceProduction(Guid.NewGuid(), matchingHexes, grants);
        StartResourceProduction(production, diceRoll, _tutorialSnapshot, canAnimate);
    }

    private GameSnapshot BuildBaseTutorialSnapshot()
    {
        var snapshot = new GameSnapshot
        {
            GameCode = "DEMO",
            YouPlayerId = TutorialYouId,
            CurrentPlayerId = TutorialYouId,
            Status = GameStatus.Playing,
            Phase = TurnPhase.Actions,
            RollUsed = true,
            TurnNumber = 4,
            LastRoll = 8,
        };

        var you = new PlayerSnapshot
        {
            Id = TutorialYouId,
            Name = "Вы",
            Color = PlayerColor.Red,
            VictoryPoints = 4,
            TribesCollected = 1,
        };
        you.Resources[ResourceType.Meat] = 3;
        you.Resources[ResourceType.Bone] = 2;
        you.Resources[ResourceType.Flint] = 2;
        you.Resources[ResourceType.Hides] = 2;
        you.Progress[ProgressType.Food] = 2;
        you.Progress[ProgressType.Hunting] = 1;
        you.Progress[ProgressType.Shelter] = 1;
        you.Progress[ProgressType.Clothing] = 1;

        var blue = new PlayerSnapshot
        {
            Id = TutorialBlueId,
            Name = "Синий вождь",
            Color = PlayerColor.Blue,
            VictoryPoints = 3,
            TribesCollected = 1,
        };
        blue.Resources[ResourceType.Meat] = 2;
        blue.Resources[ResourceType.Bone] = 1;
        blue.Resources[ResourceType.Flint] = 3;
        blue.Resources[ResourceType.Hides] = 1;
        blue.Progress[ProgressType.Food] = 1;
        blue.Progress[ProgressType.Hunting] = 1;
        blue.Progress[ProgressType.Shelter] = 0;
        blue.Progress[ProgressType.Clothing] = 1;

        var green = new PlayerSnapshot
        {
            Id = TutorialGreenId,
            Name = "Зелёный вождь",
            Color = PlayerColor.White,
            VictoryPoints = 2,
            TribesCollected = 0,
        };
        green.Resources[ResourceType.Meat] = 1;
        green.Resources[ResourceType.Bone] = 2;
        green.Resources[ResourceType.Flint] = 1;
        green.Resources[ResourceType.Hides] = 2;
        green.Progress[ProgressType.Food] = 1;
        green.Progress[ProgressType.Hunting] = 0;
        green.Progress[ProgressType.Shelter] = 1;
        green.Progress[ProgressType.Clothing] = 0;

        snapshot.Players.Add(you);
        snapshot.Players.Add(blue);
        snapshot.Players.Add(green);

        PopulateTutorialPieces(snapshot, setupStage: false);
        return snapshot;
    }

    private void PopulateTutorialPieces(GameSnapshot snapshot, bool setupStage)
    {
        if (_board is null) return;

        foreach (var player in snapshot.Players)
        {
            player.Camps.Clear();
            player.Explorers.Clear();
        }

        var occupied = new HashSet<AxialCoords>();
        var startNodes = _board.Nodes.Values
            .Where(node => node.IsStartSpace)
            .OrderBy(node => node.Coords.q)
            .ThenBy(node => node.Coords.r)
            .ToList();

        int[][] startIndices = setupStage
            ? new[] { new[] { 12 }, new[] { 6 }, new[] { 0 } }
            : new[] { new[] { 12, 14, 15 }, new[] { 6, 8, 10 }, new[] { 0, 2, 4 } };

        for (int playerIndex = 0; playerIndex < snapshot.Players.Count && playerIndex < startIndices.Length; playerIndex++)
        {
            var player = snapshot.Players[playerIndex];
            foreach (int rawIndex in startIndices[playerIndex])
            {
                if (startNodes.Count == 0) break;
                int index = Math.Clamp(rawIndex, 0, startNodes.Count - 1);
                var coords = startNodes[index].Coords;
                if (occupied.Add(coords))
                    player.Camps.Add(new CoordDto { Q = coords.q, R = coords.r });
            }

            if (setupStage) continue;

            foreach (var camp in player.Camps)
            {
                var campCoords = camp.ToCoords();
                var neighbor = campCoords.NodeGetNodeNeighbors()
                    .FirstOrDefault(candidate =>
                        _board.Nodes.ContainsKey(candidate) &&
                        !occupied.Contains(candidate) &&
                        !_board.BlockedPaths.Contains(new Path(campCoords, candidate)));

                if (neighbor is not null)
                {
                    occupied.Add(neighbor);
                    player.Explorers.Add(new CoordDto { Q = neighbor.q, R = neighbor.r });
                    break;
                }
            }
        }

        _tutorialHoveredStartNode = startNodes.FirstOrDefault(node => !occupied.Contains(node.Coords))?.Coords;
        _tutorialMoveRoute = BuildTutorialMoveRoute(occupied);
        _tutorialTribeCampNode = FindTutorialTribeCampNode(occupied);
    }

    private List<AxialCoords> BuildTutorialMoveRoute(HashSet<AxialCoords> occupied)
    {
        if (_board is null) return new List<AxialCoords>();

        foreach (var (path, exploration) in _board.ExplorationPaths)
        {
            if (exploration.ClothingRequirement == 0 && exploration.ShelterRequirement == 0)
                continue;
            if (!_board.Nodes.ContainsKey(path.from) || !_board.Nodes.ContainsKey(path.to))
                continue;
            if (occupied.Contains(path.from) || occupied.Contains(path.to))
                continue;

            var next = path.to.NodeGetNodeNeighbors()
                .FirstOrDefault(candidate =>
                    !candidate.Equals(path.from) &&
                    _board.Nodes.ContainsKey(candidate) &&
                    !occupied.Contains(candidate) &&
                    !_board.BlockedPaths.Contains(new Path(path.to, candidate)));

            if (next is not null)
                return new List<AxialCoords> { path.from, path.to, next };

            return new List<AxialCoords> { path.from, path.to };
        }

        return new List<AxialCoords>();
    }

    private AxialCoords? FindTutorialTribeCampNode(HashSet<AxialCoords> occupied)
    {
        if (_board is null) return null;

        return _board.Nodes.Values
            .Where(node => node.CanSettle3p && node.Tribe is not null && !occupied.Contains(node.Coords))
            .OrderBy(node => Math.Abs(node.Coords.q) + Math.Abs(node.Coords.r))
            .FirstOrDefault()?.Coords;
    }

    private void DrawTutorialBoardHighlights()
    {
        if (!_tutorialActive || _board is null || _snapshot?.You is not { } me) return;

        var scenario = TutorialSteps[_tutorialStepIndex].Scenario;
        float pulse = 0.5f + 0.5f * MathF.Sin(_tutorialTime * 4.5f);

        switch (scenario)
        {
            case TutorialScenario.Setup:
                foreach (var startNode in _board.Nodes.Values.Where(candidate => candidate.IsStartSpace && !IsOccupied(candidate.Coords)))
                {
                    var position = HexLayout.ToWorld(startNode.Coords);
                    bool isFeatured = _tutorialHoveredStartNode is not null && startNode.Coords.Equals(_tutorialHoveredStartNode);
                    DrawRing(
                        position,
                        isFeatured ? 0.80f + 0.08f * pulse : 0.70f,
                        isFeatured ? new Color(255, 218, 112) : new Color(184, 221, 153),
                        isFeatured ? 0.95f : 0.72f);

                    if (isFeatured)
                        DrawDisc(position, 0.42f, new Color(255, 218, 112) * (0.20f + 0.14f * pulse));
                }
                break;

            case TutorialScenario.CreateExplorer:
                foreach (var node in _board.Nodes.Values)
                {
                    if (!CanApplyActionAtNode(node, me, out _)) continue;
                    var position = HexLayout.ToWorld(node.Coords);
                    DrawDisc(position, 0.84f, new Color(135, 245, 120) * (0.32f + 0.18f * pulse));
                    DrawRing(position, 0.86f, new Color(166, 255, 150), 0.75f + 0.2f * pulse);
                }
                break;

            case TutorialScenario.ExplorationTokens:
                foreach (var (path, exploration) in _board.ExplorationPaths)
                {
                    if (exploration.ClothingRequirement == 0 && exploration.ShelterRequirement == 0)
                        continue;

                    var position = (HexLayout.ToWorld(path.from) + HexLayout.ToWorld(path.to)) / 2f;
                    DrawDisc(position, 0.68f, new Color(255, 206, 92) * (0.26f + 0.18f * pulse));
                    DrawRing(position, 0.74f + 0.10f * pulse, new Color(255, 226, 134), 0.88f);
                }
                break;

            case TutorialScenario.TribeTokens:
                foreach (var node in _board.Nodes.Values)
                {
                    if (!node.HasTribeCounter || node.Tribe is null) continue;
                    var position = HexLayout.ToWorld(node.Coords);
                    DrawDisc(position, 0.60f, new Color(255, 224, 130) * (0.18f + 0.14f * pulse));
                    DrawRing(position, 0.66f + 0.08f * pulse, new Color(255, 224, 130), 0.82f);
                }
                break;

            case TutorialScenario.ConvertToCamp:
                if (_tutorialTribeCampNode is { } tribeCoords)
                {
                    var position = HexLayout.ToWorld(tribeCoords);
                    DrawDisc(position, 1.08f, new Color(135, 245, 120) * (0.36f + 0.20f * pulse));
                    DrawRing(position, 1.16f + 0.08f * pulse, new Color(255, 224, 128), 0.94f);
                }
                break;
        }
    }

    private static List<string> WrapTutorialText(string text, float maxWidth, SpriteFontBase font)
    {
        var result = new List<string>();
        foreach (string paragraph in text.Split('\n'))
        {
            if (string.IsNullOrWhiteSpace(paragraph))
            {
                result.Add(string.Empty);
                continue;
            }
            result.AddRange(WrapText(paragraph, maxWidth, font));
        }
        return result;
    }

    private Rectangle ComputeTutorialCardRect(TutorialStep step)
    {
        const int insetX = 36;
        const float bodyFontSize = 20.5f;
        const int lineHeight = 28;
        var bodyFont = _numberFontSystem.GetFont(bodyFontSize * 1.18f);
        var lines = WrapTutorialText(step.Description, step.CardWidth - 2 * insetX - 28, bodyFont);

        int textBoxHeight = lines.Count * lineHeight + 28;
        int cardHeight = 132 + textBoxHeight + 132;
        int cardX = step.CardAnchor.X;
        int cardY = step.AnchorFromBottom ? step.CardAnchor.Y - cardHeight : step.CardAnchor.Y;
        cardX = Math.Clamp(cardX, 16, DesignArea.Width - step.CardWidth - 16);
        cardY = Math.Clamp(cardY, 16, DesignArea.Height - cardHeight - 16);
        return new Rectangle(cardX, cardY, step.CardWidth, cardHeight);
    }

    private void DrawTutorialOverlay()
    {
        if (!_tutorialActive) return;

        EnsureTutorialTextures();

        var steps = TutorialSteps;
        var step = steps[_tutorialStepIndex];
        var targetSpot = ClampToDesignArea(step.HighlightBounds());
        var targetCard = ComputeTutorialCardRect(step);

        if (!_tutorialLayoutSnapped)
        {
            _animSpot = new Vector4(targetSpot.Left, targetSpot.Top, targetSpot.Right, targetSpot.Bottom);
            _animCardPos = new Vector2(targetCard.X, targetCard.Y);
            _tutorialLayoutSnapped = true;
        }

        int spotLeft = Math.Clamp((int)MathF.Round(_animSpot.X), 0, DesignArea.Width);
        int spotTop = Math.Clamp((int)MathF.Round(_animSpot.Y), 0, DesignArea.Height);
        int spotRight = Math.Clamp((int)MathF.Round(_animSpot.Z), spotLeft, DesignArea.Width);
        int spotBottom = Math.Clamp((int)MathF.Round(_animSpot.W), spotTop, DesignArea.Height);
        var spot = new Rectangle(spotLeft, spotTop, spotRight - spotLeft, spotBottom - spotTop);

        var card = new Rectangle(
            (int)MathF.Round(_animCardPos.X),
            (int)MathF.Round(_animCardPos.Y),
            targetCard.Width,
            targetCard.Height);

        var mouse = HudMouse;
        bool mouseDown = Mouse.GetState().LeftButton == ButtonState.Pressed;
        float pulse = 0.5f + 0.5f * MathF.Sin(_tutorialTime * 3.6f);
        float fade = _tutorialFade * _tutorialFade * (3f - 2f * _tutorialFade);

        // 1. Dark atmospheric scrim outside the spotlight + feathered inner vignette along all 4 edges.
        Color dim = new Color(11, 9, 8) * 0.72f;
        if (spot.Top > 0)
            _spriteBatch.Draw(_pixel, new Rectangle(0, 0, DesignArea.Width, spot.Top), dim);
        if (spot.Bottom < DesignArea.Height)
            _spriteBatch.Draw(_pixel, new Rectangle(0, spot.Bottom, DesignArea.Width, DesignArea.Height - spot.Bottom), dim);
        if (spot.Left > 0)
            _spriteBatch.Draw(_pixel, new Rectangle(0, spot.Top, spot.Left, spot.Height), dim);
        if (spot.Right < DesignArea.Width)
            _spriteBatch.Draw(_pixel, new Rectangle(spot.Right, spot.Top, DesignArea.Width - spot.Right, spot.Height), dim);

        DrawSpotlightFeather(spot, 20, new Color(11, 9, 8) * 0.52f);

        // 2. Soft luminous warm torchlight halo + crisp beveled gold border + corner accents around the spotlight.
        DrawSoftNineSliceGlow(spot, spread: 26, new Color(255, 190, 82) * (0.24f + 0.14f * pulse));
        DrawOutline(InflateClamped(spot, 2), 2, new Color(26, 17, 10) * 0.75f);
        DrawOutline(spot, 3, new Color(246, 198, 102) * (0.86f + 0.14f * pulse));
        DrawOutline(ShrinkClamped(spot, 3), 1, new Color(255, 240, 202) * (0.35f + 0.15f * pulse));
        DrawCornerBrackets(spot, length: 20, thickness: 4, new Color(255, 228, 148) * (0.90f + 0.10f * pulse));

        // 3. Soft multi-layer Gaussian drop shadow behind the card + crisp 9-slice carved wood/stone frame.
        DrawSoftBoxShadow(card, spread: 34, offsetX: 0, offsetY: 14, new Color(6, 4, 3) * 0.72f);
        DrawSoftBoxShadow(card, spread: 14, offsetX: 0, offsetY: 4, new Color(0, 0, 0) * 0.45f);
        DrawDialogFrameNineSlice(card, border: 28);

        // Subtle warm ambient top sheen inside the stone card.
        if (_softEdgeTex is not null)
        {
            var sheen = new Rectangle(card.X + 20, card.Y + 18, card.Width - 40, 74);
            _spriteBatch.Draw(_softEdgeTex,
                new Vector2(sheen.X, sheen.Y),
                null,
                new Color(255, 216, 142) * 0.09f,
                MathHelper.PiOver2,
                new Vector2(0, 1),
                new Vector2(sheen.Height / (float)_softEdgeTex.Width, sheen.Width),
                SpriteEffects.None,
                0f);
        }

        const int insetX = 36;

        // 4. Header: rounded pill stage badge, step counter, and tactile Exit button.
        _tutorialExitButton = new Rectangle(card.Right - insetX - 104, card.Y + 26, 104, 34);
        DrawTutorialButton("barter-stone", _tutorialExitButton, "Выход", 18, true, mouse, mouseDown, isPrimary: false);

        string badgeText = $"{step.Stage}  ·  {_tutorialStepIndex + 1}/{steps.Length}";
        var badgeFont = _numberFontSystem.GetFont(18.5f * 1.18f);
        var badgeMeasure = badgeFont.MeasureString(badgeText);
        int maxBadgeW = _tutorialExitButton.Left - card.X - insetX - 14;
        int pillW = Math.Min(maxBadgeW, (int)MathF.Ceiling(badgeMeasure.X) + 28);
        var pillRect = new Rectangle(card.X + insetX, card.Y + 27, pillW, 32);
        DrawPill(pillRect, new Color(24, 19, 16) * 0.78f);
        DrawPillOutline(pillRect, new Color(224, 174, 96) * 0.45f);

        float badgeScale = Math.Min(1f, (pillW - 22) / Math.Max(1f, badgeMeasure.X));
        var badgePos = new Vector2(
            pillRect.X + (pillRect.Width - badgeMeasure.X * badgeScale) / 2f,
            pillRect.Y + (pillRect.Height - badgeMeasure.Y * badgeScale) / 2f);
        DrawShadowedString(badgeFont, badgeText, badgePos, new Color(245, 202, 118) * fade, badgeScale);

        // 5. Card Title with crisp drop shadow + tapered golden divider with diamond ornament.
        var titleFont = _numberFontSystem.GetFont(28 * 1.18f);
        var titleBox = new Rectangle(card.X + insetX, card.Y + 68, card.Width - 2 * insetX, 40);
        var titleSize = titleFont.MeasureString(step.Title);
        float titleScale = Math.Min(1f, titleBox.Width / Math.Max(1f, titleSize.X));
        var titlePos = new Vector2(titleBox.X, titleBox.Y + (titleBox.Height - titleSize.Y * titleScale) / 2f);
        DrawShadowedString(titleFont, step.Title, titlePos, Ivory * fade, titleScale, shadowOffset: 2f);

        DrawTaperedDivider(card.X + insetX, card.Y + 116, card.Width - 2 * insetX, TradeGold * 0.85f);

        // 6. Recessed stone well framing the body text with subtle inner depth.
        const float bodyFontSize = 20.5f;
        const int lineHeight = 28;
        var bodyFont = _numberFontSystem.GetFont(bodyFontSize * 1.18f);
        var lines = WrapTutorialText(step.Description, card.Width - 2 * insetX - 28, bodyFont);

        var textWell = new Rectangle(card.X + insetX, card.Y + 130, card.Width - 2 * insetX, lines.Count * lineHeight + 28);
        _spriteBatch.Draw(_pixel, textWell, new Color(18, 14, 12) * 0.46f);
        _spriteBatch.Draw(_pixel, new Rectangle(textWell.X, textWell.Y, textWell.Width, 2), Color.Black * 0.48f);
        _spriteBatch.Draw(_pixel, new Rectangle(textWell.X, textWell.Bottom - 1, textWell.Width, 1), new Color(255, 224, 170) * 0.16f);
        _spriteBatch.Draw(_pixel, new Rectangle(textWell.X, textWell.Y, 1, textWell.Height), Color.Black * 0.30f);
        _spriteBatch.Draw(_pixel, new Rectangle(textWell.Right - 1, textWell.Y, 1, textWell.Height), Color.Black * 0.30f);

        int textY = textWell.Y + 14;
        var bodyColor = new Color(242, 230, 206) * fade;
        foreach (string line in lines)
        {
            if (line.Length > 0)
                DrawShadowedString(bodyFont, line, new Vector2(textWell.X + 14, textY), bodyColor, 1f, shadowOffset: 1.5f);
            textY += lineHeight;
        }

        // 7. Smooth anti-aliased progress dots with elongated glowing gold pill for the active step.
        const int dotSize = 8;
        const int activePillWidth = 22;
        const int dotGap = 6;
        int totalDotsWidth = (steps.Length - 1) * dotSize + activePillWidth + (steps.Length - 1) * dotGap;
        int dotX = card.Center.X - totalDotsWidth / 2;
        int dotY = card.Bottom - 114;
        for (int i = 0; i < steps.Length; i++)
        {
            if (i == _tutorialStepIndex)
            {
                var activeRect = new Rectangle(dotX, dotY - 1, activePillWidth, dotSize + 2);
                DrawSoftBoxShadow(activeRect, spread: 8, offsetX: 0, offsetY: 0, new Color(255, 202, 92) * (0.45f + 0.2f * pulse));
                DrawPill(activeRect, new Color(255, 214, 114));
                dotX += activePillWidth + dotGap;
            }
            else
            {
                var dotRect = new Rectangle(dotX, dotY, dotSize, dotSize);
                _spriteBatch.Draw(_circle, new Rectangle(dotRect.X, dotRect.Y + 1, dotSize, dotSize), Color.Black * 0.55f);
                Color dotColor = i < _tutorialStepIndex
                    ? new Color(196, 152, 88)
                    : new Color(92, 84, 77);
                _spriteBatch.Draw(_circle, dotRect, dotColor);
                dotX += dotSize + dotGap;
            }
        }

        // 8. Tactile navigation buttons with soft shadows & hover glow.
        int buttonY = card.Bottom - 92;
        int innerWidth = card.Width - 2 * insetX;
        const int buttonGap = 14;
        int prevWidth = (innerWidth - buttonGap) * 43 / 100;
        int nextWidth = innerWidth - buttonGap - prevWidth;

        _tutorialPrevButton = new Rectangle(card.X + insetX, buttonY, prevWidth, 52);
        _tutorialNextButton = new Rectangle(_tutorialPrevButton.Right + buttonGap, buttonY, nextWidth, 52);

        bool canGoBack = _tutorialStepIndex > 0;
        bool isLast = _tutorialStepIndex == steps.Length - 1;

        DrawTutorialButton("barter-stone", _tutorialPrevButton, "Назад", 23, canGoBack, mouse, mouseDown, isPrimary: false);
        DrawTutorialButton("barter-gold", _tutorialNextButton, isLast ? "Завершить" : "Далее", 24, true, mouse, mouseDown, isPrimary: true);

        // 9. Subtle keyboard hint at the bottom.
        const string hintText = "Стрелки / Пробел — листать · Esc — выход";
        var hintFont = _numberFontSystem.GetFont(15.5f * 1.18f);
        var hintSize = hintFont.MeasureString(hintText);
        var hintPos = new Vector2(card.Center.X - hintSize.X / 2f, card.Bottom - 34);
        DrawShadowedString(hintFont, hintText, hintPos, new Color(188, 173, 148) * 0.78f, 1f, shadowOffset: 1f);
    }

    private void DrawTutorialButton(string skin, Rectangle bounds, string text, int fontSize,
        bool enabled, Point mouse, bool mouseDown, bool isPrimary)
    {
        bool hovered = enabled && bounds.Contains(mouse);
        bool pressed = hovered && mouseDown;
        var drawBounds = pressed ? new Rectangle(bounds.X, bounds.Y + 2, bounds.Width, bounds.Height) : bounds;

        DrawSoftBoxShadow(drawBounds, spread: pressed ? 6 : 12, offsetX: 0, offsetY: pressed ? 2 : 5,
            Color.Black * (enabled ? 0.56f : 0.28f));

        if (hovered)
            DrawSoftBoxShadow(drawBounds, spread: 14, offsetX: 0, offsetY: 0,
                (isPrimary ? new Color(255, 206, 102) : new Color(235, 212, 168)) * (pressed ? 0.18f : 0.34f));

        var tint = !enabled ? new Color(142, 136, 130)
            : pressed ? new Color(224, 218, 210)
            : hovered ? new Color(255, 250, 240)
            : Color.White;
        Art(skin, drawBounds, tint);

        if (hovered && !pressed)
            _spriteBatch.Draw(_pixel, new Rectangle(drawBounds.X + 8, drawBounds.Y + 4, drawBounds.Width - 16, drawBounds.Height - 8),
                new Color(255, 232, 175) * 0.09f);

        var labelBox = drawBounds;
        labelBox.Inflate(-Math.Max(6, drawBounds.Width / 12), -Math.Max(4, drawBounds.Height / 8));
        var font = _numberFontSystem.GetFont(fontSize * 1.18f);
        var ink = font.TextBounds(text, Vector2.Zero);
        float width = Math.Max(1f, ink.X2 - ink.X);
        float height = Math.Max(1f, ink.Y2 - ink.Y);
        float scale = Math.Min(1f, Math.Min(labelBox.Width / width, labelBox.Height / height));
        var center = labelBox.Location.ToVector2() + labelBox.Size.ToVector2() * 0.5f;
        var pos = new Vector2(center.X - (ink.X + ink.X2) * 0.5f * scale, center.Y - (ink.Y + ink.Y2) * 0.5f * scale);

        var textColor = enabled ? (isPrimary ? new Color(255, 246, 224) : Ivory) : new Color(172, 168, 162);
        DrawShadowedString(font, text, pos, textColor, scale, shadowOffset: 1.8f);
    }

    private void DrawDialogFrameNineSlice(Rectangle bounds, int border)
    {
        var texture = _art["action-dialog-frame"];
        const int sourceBorder = 92;
        int b = Math.Min(border, Math.Min(bounds.Width / 2, bounds.Height / 2));

        for (int row = 0; row < 3; row++)
        for (int col = 0; col < 3; col++)
        {
            int sx = col == 2 ? texture.Width - sourceBorder : col * sourceBorder;
            int sy = row == 2 ? texture.Height - sourceBorder : row * sourceBorder;
            var source = new Rectangle(sx, sy,
                col == 1 ? texture.Width - 2 * sourceBorder : sourceBorder,
                row == 1 ? texture.Height - 2 * sourceBorder : sourceBorder);
            int dx = col == 2 ? bounds.Right - b : bounds.X + col * b;
            int dy = row == 2 ? bounds.Bottom - b : bounds.Y + row * b;
            var dest = new Rectangle(dx, dy,
                col == 1 ? Math.Max(0, bounds.Width - 2 * b) : b,
                row == 1 ? Math.Max(0, bounds.Height - 2 * b) : b);
            if (dest.Width > 0 && dest.Height > 0)
                _spriteBatch.Draw(texture, dest, source, Color.White);
        }
    }

    private void DrawSoftBoxShadow(Rectangle rect, int spread, int offsetX, int offsetY, Color color)
    {
        if (_softShadowTex is null) return;

        var expanded = new Rectangle(
            rect.X - spread + offsetX,
            rect.Y - spread + offsetY,
            rect.Width + 2 * spread,
            rect.Height + 2 * spread);

        DrawNineSliceTexture(_softShadowTex, 32, expanded, spread, color);
    }

    private void DrawSoftNineSliceGlow(Rectangle spot, int spread, Color color)
    {
        if (_softShadowTex is null) return;
        var expanded = new Rectangle(
            spot.X - spread,
            spot.Y - spread,
            spot.Width + 2 * spread,
            spot.Height + 2 * spread);
        DrawNineSliceTexture(_softShadowTex, 32, expanded, spread, color, skipCenter: true);
    }

    private void DrawNineSliceTexture(Texture2D texture, int srcBorder, Rectangle dest, int dstBorder,
        Color color, bool skipCenter = false)
    {
        int b = Math.Min(dstBorder, Math.Min(dest.Width / 2, dest.Height / 2));
        for (int row = 0; row < 3; row++)
        for (int col = 0; col < 3; col++)
        {
            if (skipCenter && row == 1 && col == 1) continue;

            int sx = col == 2 ? texture.Width - srcBorder : col * srcBorder;
            int sy = row == 2 ? texture.Height - srcBorder : row * srcBorder;
            var source = new Rectangle(sx, sy,
                col == 1 ? texture.Width - 2 * srcBorder : srcBorder,
                row == 1 ? texture.Height - 2 * srcBorder : srcBorder);
            int dx = col == 2 ? dest.Right - b : dest.X + col * b;
            int dy = row == 2 ? dest.Bottom - b : dest.Y + row * b;
            var target = new Rectangle(dx, dy,
                col == 1 ? Math.Max(0, dest.Width - 2 * b) : b,
                row == 1 ? Math.Max(0, dest.Height - 2 * b) : b);
            if (target.Width > 0 && target.Height > 0)
                _spriteBatch.Draw(texture, target, source, color);
        }
    }

    private void DrawSpotlightFeather(Rectangle spot, int feather, Color color)
    {
        if (_softEdgeTex is null || spot.Width <= 4 || spot.Height <= 4) return;
        int f = Math.Min(feather, Math.Min(spot.Width / 2, spot.Height / 2));
        float invW = 1f / _softEdgeTex.Width;

        _spriteBatch.Draw(_softEdgeTex, new Rectangle(spot.Left, spot.Top, f, spot.Height), color);
        _spriteBatch.Draw(_softEdgeTex, new Rectangle(spot.Right - f, spot.Top, f, spot.Height), null, color,
            0f, Vector2.Zero, SpriteEffects.FlipHorizontally, 0f);
        _spriteBatch.Draw(_softEdgeTex, new Vector2(spot.Left, spot.Top), null, color,
            MathHelper.PiOver2, new Vector2(0, 1), new Vector2(f * invW, spot.Width), SpriteEffects.None, 0f);
        _spriteBatch.Draw(_softEdgeTex, new Vector2(spot.Left, spot.Bottom), null, color,
            -MathHelper.PiOver2, new Vector2(0, 0), new Vector2(f * invW, spot.Width), SpriteEffects.None, 0f);
    }

    private void DrawCornerBrackets(Rectangle rect, int length, int thickness, Color color)
    {
        int len = Math.Min(length, Math.Min(rect.Width / 3, rect.Height / 3));
        if (len <= 0) return;

        _spriteBatch.Draw(_pixel, new Rectangle(rect.Left - 1, rect.Top - 1, len, thickness), color);
        _spriteBatch.Draw(_pixel, new Rectangle(rect.Left - 1, rect.Top - 1, thickness, len), color);
        _spriteBatch.Draw(_pixel, new Rectangle(rect.Right - len + 1, rect.Top - 1, len, thickness), color);
        _spriteBatch.Draw(_pixel, new Rectangle(rect.Right - thickness + 1, rect.Top - 1, thickness, len), color);
        _spriteBatch.Draw(_pixel, new Rectangle(rect.Left - 1, rect.Bottom - thickness + 1, len, thickness), color);
        _spriteBatch.Draw(_pixel, new Rectangle(rect.Left - 1, rect.Bottom - len + 1, thickness, len), color);
        _spriteBatch.Draw(_pixel, new Rectangle(rect.Right - len + 1, rect.Bottom - thickness + 1, len, thickness), color);
        _spriteBatch.Draw(_pixel, new Rectangle(rect.Right - thickness + 1, rect.Bottom - len + 1, thickness, len), color);
    }

    private void DrawTaperedDivider(int x, int y, int width, Color color)
    {
        if (_softEdgeTex is null || width <= 16) return;

        int half = width / 2;
        _spriteBatch.Draw(_softEdgeTex, new Rectangle(x, y, half, 2), null, color,
            0f, Vector2.Zero, SpriteEffects.FlipHorizontally, 0f);
        _spriteBatch.Draw(_softEdgeTex, new Rectangle(x + half, y, width - half, 2), color);

        var center = new Vector2(x + width / 2f, y + 1f);
        DrawDiamond(center, 9f, new Color(20, 14, 10) * 0.7f);
        DrawDiamond(center, 6f, new Color(255, 222, 134));
    }

    private void DrawPill(Rectangle rect, Color color)
    {
        int d = Math.Min(rect.Height, rect.Width);
        int r = d / 2;
        _spriteBatch.Draw(_circle, new Rectangle(rect.Left, rect.Top, d, d), color);
        _spriteBatch.Draw(_circle, new Rectangle(rect.Right - d, rect.Top, d, d), color);
        if (rect.Width > d)
            _spriteBatch.Draw(_pixel, new Rectangle(rect.Left + r, rect.Top, rect.Width - d, rect.Height), color);
    }

    private void DrawPillOutline(Rectangle rect, Color color)
    {
        int r = Math.Min(rect.Height, rect.Width) / 2;
        if (rect.Width <= 2 * r) return;
        _spriteBatch.Draw(_pixel, new Rectangle(rect.Left + r, rect.Top, rect.Width - 2 * r, 1), color);
        _spriteBatch.Draw(_pixel, new Rectangle(rect.Left + r, rect.Bottom - 1, rect.Width - 2 * r, 1), color);
    }

    private void DrawShadowedString(SpriteFontBase font, string text, Vector2 pos, Color color,
        float scale, float shadowOffset = 1.5f)
    {
        var shadowColor = new Color(8, 6, 5) * (0.72f * (color.A / 255f));
        _spriteBatch.DrawString(font, text, pos + new Vector2(shadowOffset * 0.5f, shadowOffset), shadowColor, scale: new Vector2(scale));
        _spriteBatch.DrawString(font, text, pos, color, scale: new Vector2(scale));
    }

    private void DrawOutline(Rectangle rect, int thickness, Color color)
    {
        _spriteBatch.Draw(_pixel, new Rectangle(rect.Left, rect.Top, rect.Width, thickness), color);
        _spriteBatch.Draw(_pixel, new Rectangle(rect.Left, rect.Bottom - thickness, rect.Width, thickness), color);
        _spriteBatch.Draw(_pixel, new Rectangle(rect.Left, rect.Top + thickness, thickness, Math.Max(0, rect.Height - 2 * thickness)), color);
        _spriteBatch.Draw(_pixel, new Rectangle(rect.Right - thickness, rect.Top + thickness, thickness, Math.Max(0, rect.Height - 2 * thickness)), color);
    }

    private static Rectangle InflateClamped(Rectangle rect, int amount)
    {
        rect.Inflate(amount, amount);
        return ClampToDesignArea(rect);
    }

    private static Rectangle ShrinkClamped(Rectangle rect, int amount)
    {
        int w = Math.Max(0, rect.Width - 2 * amount);
        int h = Math.Max(0, rect.Height - 2 * amount);
        return ClampToDesignArea(new Rectangle(rect.X + amount, rect.Y + amount, w, h));
    }

    private static Rectangle ClampToDesignArea(Rectangle rect)
    {
        int left = Math.Clamp(rect.Left, 0, DesignArea.Width);
        int top = Math.Clamp(rect.Top, 0, DesignArea.Height);
        int right = Math.Clamp(rect.Right, left, DesignArea.Width);
        int bottom = Math.Clamp(rect.Bottom, top, DesignArea.Height);
        return new Rectangle(left, top, right - left, bottom - top);
    }
}
