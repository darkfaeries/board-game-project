using FontStashSharp;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using System;
using System.Collections.Generic;
using System.Linq;

namespace GameClient;

public partial class MapScreen
{
    private sealed record TutorialStep(
        string Title,
        string Description,
        Func<Rectangle> HighlightBounds,
        Point CardAnchor,
        bool AnchorFromBottom = false,
        TurnPhase DemoPhase = TurnPhase.Actions,
        bool DemoRollUsed = true,
        bool ShowExploreMenu = false);

    public bool IsTutorialActive => _tutorialActive;
    public event Action? TutorialFinished;

    private bool _tutorialActive;
    private int _tutorialStepIndex;
    private float _tutorialTime;
    private GameSnapshot? _tutorialSnapshot;
    private GameSnapshot? _savedLiveSnapshot;
    private HashSet<AxialCoords>? _savedCollectedTribeNodes;
    private KeyboardState _prevTutorialKeyboard;
    private bool _tutorialKeyboardInitialized;

    private Rectangle _tutorialPrevButton;
    private Rectangle _tutorialNextButton;
    private Rectangle _tutorialExitButton;

    private TutorialStep[]? _tutorialSteps;

    private TutorialStep[] TutorialSteps => _tutorialSteps ??= new[]
    {
        new TutorialStep(
            Title: "Игровое поле",
            Description: "Здесь разворачивается партия. Гексы с числами приносят ресурсы соседним лагерям, когда на кубиках выпадает их число. По тропам ходят исследователи (ромбы), а лагеря (круги) закрепляют ваши владения на карте.",
            HighlightBounds: () => InflateClamped(MapArea, 4),
            CardAnchor: new Point(1392, 300)),

        new TutorialStep(
            Title: "Индикатор хода",
            Description: "Показывает, чей сейчас ход и номер текущего раунда. Во время обычной партии при наведении на эту панель отображаются ваше имя и код игровой комнаты.",
            HighlightBounds: () => new Rectangle(18, 14, 458, 96),
            CardAnchor: new Point(28, 134)),

        new TutorialStep(
            Title: "Участники и победные очки",
            Description: "Карточки всех племён и их победные очки. Чтобы победить, нужно первым набрать 10 очков. В игре наведение на любую карточку показывает ресурсы, лагеря, исследователей и собранные племена игрока.",
            HighlightBounds: () =>
            {
                int count = Math.Max(1, _snapshot?.Players.Count ?? 3);
                return new Rectangle(494, 8, count * 290 - 2, 104);
            },
            CardAnchor: new Point(668, 134)),

        new TutorialStep(
            Title: "Кнопка «Меню»",
            Description: "Возвращает в главное меню. Во время обычной партии позволяет выйти в меню и позже вернуться обратно, не покидая игровую комнату.",
            HighlightBounds: () => InflateClamped(MenuButton, 8),
            CardAnchor: new Point(1376, 122)),

        new TutorialStep(
            Title: "Запас ресурсов",
            Description: "Ваши ресурсы: мясо, кость, кремень и шкуры. Они тратятся на развитие племени, исследователей, постройку лагерей и торговлю. Если при выпадении 7 у вас больше 7 карт — половину придётся сбросить.",
            HighlightBounds: () => new Rectangle(22, 952, 752, 116),
            CardAnchor: new Point(138, 932),
            AnchorFromBottom: true),

        new TutorialStep(
            Title: "Строка фазы и броска",
            Description: "Показывает текущую фазу хода (бросок, торговля или действия) и выпавшее значение кубиков. Во время выбора целей на карте здесь же появляются подсказки.",
            HighlightBounds: () => new Rectangle(788, 962, 644, 68),
            CardAnchor: new Point(850, 938),
            AnchorFromBottom: true),

        new TutorialStep(
            Title: "Ваше племя",
            Description: "Портрет и цвет вашего племени. Фигуры этого цвета на карте принадлежат вам: круги обозначают лагеря, а ромбы — ваших исследователей.",
            HighlightBounds: () => new Rectangle(1496, 140, 374, 198),
            CardAnchor: new Point(950, 144)),

        new TutorialStep(
            Title: "Развитие племени",
            Description: "Четыре ветки развития: Пища увеличивает дальность хода исследователей, Охота помогает против опасностей, а Жилище и Одежда открывают сложные пути исследования. В фазу действий жмите «+», чтобы повысить уровень.",
            HighlightBounds: () => new Rectangle(1496, 354, 374, 242),
            CardAnchor: new Point(950, 318)),

        new TutorialStep(
            Title: "Кнопка «Исследовать»",
            Description: "Доступна в фазу действий и открывает два варианта: «Создать исследователя» (мясо и шкуры, ставится рядом с вашим лагерем, максимум 2) и «Переместить» (проложить маршрут по соседним узлам за мясо).",
            HighlightBounds: () => new Rectangle(1172, 602, 699, 156),
            CardAnchor: new Point(624, 520),
            ShowExploreMenu: true),

        new TutorialStep(
            Title: "Кнопка «Лагерь»",
            Description: "Доступна в фазу действий. Превращает вашего исследователя, стоящего на узле с жетоном племени, в новый лагерь за шкуры, кость и кремень. Лагеря приносят победные очки и ресурсы с соседних гексов.",
            HighlightBounds: () => InflateClamped(CampButton, 8),
            CardAnchor: new Point(950, 586)),

        new TutorialStep(
            Title: "Кнопка «Обмен»",
            Description: "Доступна в фазу торговли. Открывает окно бартера, где можно предложить обмен другому игроку или обменять в банке три разных вида ресурсов на один нужный.",
            HighlightBounds: () => InflateClamped(TradeButton, 8),
            CardAnchor: new Point(950, 676),
            DemoPhase: TurnPhase.Trade,
            DemoRollUsed: true),

        new TutorialStep(
            Title: "Кнопка управления ходом",
            Description: "Главная кнопка хода. В начале хода она бросает кубики, затем последовательно переключает фазы (бросок, торговля, действия), а в конце фазы действий завершает ход и передаёт его следующему игроку.",
            HighlightBounds: () => InflateClamped(EndTurnButton, 8),
            CardAnchor: new Point(950, 1044),
            AnchorFromBottom: true,
            DemoPhase: TurnPhase.Roll,
            DemoRollUsed: false),
    };

    public void StartTutorial()
    {
        if (!_tutorialActive)
        {
            _savedLiveSnapshot = _snapshot;
            _savedCollectedTribeNodes = new HashSet<AxialCoords>(_collectedTribeNodes);
        }

        _tutorialActive = true;
        _tutorialStepIndex = 0;
        _tutorialTime = 0f;
        _tutorialKeyboardInitialized = false;
        _message = null;
        _messageSeconds = 0f;
        _tradeOpen = false;
        _boardActionMode = BoardActionMode.None;
        _selectedExplorer = null;
        _selectedRoute.Clear();
        _collectedTribeNodes.Clear();
        _tribeCounterPlayerCount = null;
        Busy = false;

        _tutorialSnapshot = BuildTutorialSnapshot();
        ApplySnapshot(_tutorialSnapshot);
        ApplyTutorialStepState();
        ResetPointerInput();
    }

    public void StopTutorial()
    {
        if (!_tutorialActive) return;

        _tutorialActive = false;
        _exploreOpen = false;
        _tradeOpen = false;
        _tutorialSnapshot = null;
        _tutorialKeyboardInitialized = false;
        _collectedTribeNodes.Clear();
        if (_savedCollectedTribeNodes is not null)
        {
            foreach (var coord in _savedCollectedTribeNodes)
                _collectedTribeNodes.Add(coord);
        }
        _savedCollectedTribeNodes = null;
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
                RebuildBoardMesh();
            }
        }

        ResetPointerInput();
    }

    private void UpdateTutorial(GameTime gameTime, bool windowActive)
    {
        _tutorialTime += (float)gameTime.ElapsedGameTime.TotalSeconds;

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
            ApplyTutorialStepState();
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
            ApplyTutorialStepState();
        }
    }

    private void ApplyTutorialStepState()
    {
        if (_tutorialSnapshot is null) return;

        var step = TutorialSteps[_tutorialStepIndex];
        _tutorialSnapshot.Phase = step.DemoPhase;
        _tutorialSnapshot.RollUsed = step.DemoRollUsed;
        _tutorialSnapshot.LastRoll = step.DemoRollUsed ? 8 : null;
        _exploreOpen = step.ShowExploreMenu;
        _tradeOpen = false;
        _boardActionMode = BoardActionMode.None;
    }

    private GameSnapshot BuildTutorialSnapshot()
    {
        var youId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var blueId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var greenId = Guid.Parse("33333333-3333-3333-3333-333333333333");

        var snapshot = new GameSnapshot
        {
            GameCode = "DEMO",
            YouPlayerId = youId,
            CurrentPlayerId = youId,
            Status = GameStatus.Playing,
            Phase = TurnPhase.Actions,
            RollUsed = true,
            TurnNumber = 4,
            LastRoll = 8,
        };

        var you = new PlayerSnapshot
        {
            Id = youId,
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
        you.Progress[ProgressType.Clothing] = 0;

        var blue = new PlayerSnapshot
        {
            Id = blueId,
            Name = "Синий вождь",
            Color = PlayerColor.Blue,
            VictoryPoints = 3,
            TribesCollected = 0,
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
            Id = greenId,
            Name = "Зелёный вождь",
            Color = PlayerColor.White,
            VictoryPoints = 3,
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

        PopulateTutorialPieces(snapshot);
        return snapshot;
    }

    private void PopulateTutorialPieces(GameSnapshot snapshot)
    {
        if (_board is null) return;

        var occupied = new HashSet<AxialCoords>();
        var startNodes = _board.Nodes.Values
            .Where(node => node.IsStartSpace)
            .OrderBy(node => node.Coords.q)
            .ThenBy(node => node.Coords.r)
            .ToList();

        // Pick spread-out start spaces for each player so camps are clearly visible across Africa.
        int[][] startIndices =
        {
            new[] { 12, 14, 15 },
            new[] { 6, 8, 10 },
            new[] { 0, 2, 4 },
        };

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

            // Place one explorer on a valid unoccupied node adjacent to one of the player's camps.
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
    }

    private void DrawTutorialOverlay()
    {
        if (!_tutorialActive) return;

        var steps = TutorialSteps;
        var step = steps[_tutorialStepIndex];
        var spot = ClampToDesignArea(step.HighlightBounds());
        var mouse = HudMouse;

        // Dim everything outside the highlighted element using 4 surrounding rectangles.
        Color dim = Color.Black * 0.68f;
        if (spot.Top > 0)
            _spriteBatch.Draw(_pixel, new Rectangle(0, 0, DesignArea.Width, spot.Top), dim);
        if (spot.Bottom < DesignArea.Height)
            _spriteBatch.Draw(_pixel, new Rectangle(0, spot.Bottom, DesignArea.Width, DesignArea.Height - spot.Bottom), dim);
        if (spot.Left > 0)
            _spriteBatch.Draw(_pixel, new Rectangle(0, spot.Top, spot.Left, spot.Height), dim);
        if (spot.Right < DesignArea.Width)
            _spriteBatch.Draw(_pixel, new Rectangle(spot.Right, spot.Top, DesignArea.Width - spot.Right, spot.Height), dim);

        // Pulsing golden spotlight frame around the active element.
        float pulse = 0.5f + 0.5f * MathF.Sin(_tutorialTime * 4.2f);
        var outerGlow = InflateClamped(spot, 5);
        DrawOutline(outerGlow, 5, new Color(255, 198, 92) * (0.24f + 0.22f * pulse));
        DrawOutline(spot, 4, new Color(255, 218, 122) * (0.85f + 0.15f * pulse));

        // Layout and draw the explanation card.
        const int cardWidth = 512;
        const int insetX = 38;
        const int bodyFontSize = 23;
        const int lineHeight = 30;
        var bodyFont = _numberFontSystem.GetFont(bodyFontSize * 1.18f);
        var lines = WrapText(step.Description, cardWidth - 2 * insetX, bodyFont);

        int cardHeight = 128 + lines.Count * lineHeight + 110;
        int cardX = step.CardAnchor.X;
        int cardY = step.AnchorFromBottom ? step.CardAnchor.Y - cardHeight : step.CardAnchor.Y;
        cardX = Math.Clamp(cardX, 16, DesignArea.Width - cardWidth - 16);
        cardY = Math.Clamp(cardY, 16, DesignArea.Height - cardHeight - 16);
        var card = new Rectangle(cardX, cardY, cardWidth, cardHeight);

        _spriteBatch.Draw(_pixel, new Rectangle(card.X + 8, card.Y + 10, card.Width, card.Height), Color.Black * 0.45f);
        Art("action-dialog-frame", card);

        // Step counter and exit button.
        var stepFont = _numberFontSystem.GetFont(21 * 1.18f);
        _spriteBatch.DrawString(stepFont, $"Шаг {_tutorialStepIndex + 1} из {steps.Length}",
            new Vector2(card.X + insetX, card.Y + 30), new Color(240, 196, 112));

        _tutorialExitButton = new Rectangle(card.Right - insetX - 116, card.Y + 25, 116, 36);
        DrawTradeControl("barter-stone", _tutorialExitButton, "Выход", 19, true, mouse);

        // Title and divider.
        Label(step.Title, new Rectangle(card.X + insetX, card.Y + 66, cardWidth - 2 * insetX, 40), 30);
        _spriteBatch.Draw(_pixel, new Rectangle(card.X + insetX, card.Y + 112, cardWidth - 2 * insetX, 2), TradeGold * 0.65f);

        // Body explanation lines.
        int textY = card.Y + 126;
        var bodyColor = new Color(238, 224, 198);
        foreach (string line in lines)
        {
            var pos = new Vector2(card.X + insetX, textY);
            _spriteBatch.DrawString(bodyFont, line, pos, bodyColor);
            textY += lineHeight;
        }

        // Step progress dots.
        const int dotSize = 10;
        const int dotGap = 8;
        int dotsWidth = steps.Length * dotSize + (steps.Length - 1) * dotGap;
        int dotStartX = card.Center.X - dotsWidth / 2;
        int dotY = card.Bottom - 98;
        for (int i = 0; i < steps.Length; i++)
        {
            var dotRect = new Rectangle(dotStartX + i * (dotSize + dotGap), dotY, dotSize, dotSize);
            Color dotColor = i == _tutorialStepIndex
                ? new Color(255, 212, 110)
                : i < _tutorialStepIndex
                    ? new Color(186, 145, 86)
                    : new Color(84, 78, 72);
            _spriteBatch.Draw(_pixel, dotRect, dotColor);
        }

        // Navigation buttons.
        int buttonY = card.Bottom - 74;
        int innerWidth = cardWidth - 2 * insetX;
        const int buttonGap = 16;
        int prevWidth = (innerWidth - buttonGap) * 44 / 100;
        int nextWidth = innerWidth - buttonGap - prevWidth;

        _tutorialPrevButton = new Rectangle(card.X + insetX, buttonY, prevWidth, 50);
        _tutorialNextButton = new Rectangle(_tutorialPrevButton.Right + buttonGap, buttonY, nextWidth, 50);

        bool canGoBack = _tutorialStepIndex > 0;
        bool isLast = _tutorialStepIndex == steps.Length - 1;

        DrawTradeControl("barter-stone", _tutorialPrevButton, "Назад", 24, canGoBack, mouse);
        DrawTradeControl("barter-gold", _tutorialNextButton, isLast ? "Завершить" : "Далее", 25, true, mouse);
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

    private static Rectangle ClampToDesignArea(Rectangle rect)
    {
        int left = Math.Clamp(rect.Left, 0, DesignArea.Width);
        int top = Math.Clamp(rect.Top, 0, DesignArea.Height);
        int right = Math.Clamp(rect.Right, left, DesignArea.Width);
        int bottom = Math.Clamp(rect.Bottom, top, DesignArea.Height);
        return new Rectangle(left, top, right - left, bottom - top);
    }
}
