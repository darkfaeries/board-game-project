using Microsoft.Xna.Framework;
using Myra.Graphics2D;
using Myra.Graphics2D.Brushes;
using Myra.Graphics2D.UI;

namespace GameClient;

public partial class Client
{
    private const int AchievementRowsPerPage = 4;
    private const string SecretVolchekSequence = "volchek777";

    private IReadOnlyList<AchievementUnlockedEvent> _listedAchievements = Array.Empty<AchievementUnlockedEvent>();
    private AchievementUnlockedEvent? _secretVolchekAchievement;
    private readonly bool[] _secretPrevScancodes = new bool[100];
    private readonly List<char> _secretPressedChars = new(8);
    private string _secretInputBuffer = "";
    private CancellationTokenSource? _achievementsRequest;
    private int _achievementFilter; // 0 = All, 1 = Unlocked, 2 = In Progress
    private int _achievementPage;

    private void OpenAchievements()
    {
        _achievementFilter = 0;
        _achievementPage = 0;
        _listedAchievements = MergeLocalAchievements(_listedAchievements);
        OpenRoomPage(RoomPage.Achievements);
        RefreshAchievements();
    }

    private void CancelAchievementsRequest()
    {
        _achievementsRequest?.Cancel();
        _achievementsRequest = null;
    }

    private void UpdateSecretAchievementInput()
    {
        bool typingInTextBox = _appState == AppState.MainMenu && _roomDesktop?.FocusedKeyboardWidget is TextBox;
        bool acceptInput = IsActive && !typingInTextBox;
        SdlInput.PollPhysicalAlphanumericPresses(_secretPrevScancodes, _secretPressedChars, acceptInput);

        if (!acceptInput)
        {
            _secretInputBuffer = "";
            return;
        }

        foreach (char ch in _secretPressedChars)
        {
            _secretInputBuffer += ch;
            if (_secretInputBuffer.Length > SecretVolchekSequence.Length)
                _secretInputBuffer = _secretInputBuffer[^SecretVolchekSequence.Length..];

            if (string.Equals(_secretInputBuffer, SecretVolchekSequence, StringComparison.Ordinal))
            {
                _secretInputBuffer = "";
                UnlockSecretVolchekAchievement();
            }
        }
    }

    private void UnlockSecretVolchekAchievement()
    {
        _secretVolchekAchievement ??= new AchievementUnlockedEvent(
            Username: _networkClient.AuthenticatedUsername ?? _playerName,
            Code: AchievementPresentation.SecretVolchekCode,
            Title: "Секрет volchek777",
            Description: "Вы нашли тайную комбинацию клавиш!",
            TargetCount: 1,
            CurrentCount: 1,
            IsUnlocked: true,
            UnlockedAt: DateTime.UtcNow);

        var unlocked = _secretVolchekAchievement;
        _menuUpdates.Enqueue(() =>
        {
            _achievementToasts?.Enqueue(unlocked);
            ApplyLiveAchievementUnlock(unlocked);
        });
    }

    private IReadOnlyList<AchievementUnlockedEvent> MergeLocalAchievements(IEnumerable<AchievementUnlockedEvent> items)
    {
        var list = items.ToList();
        if (_secretVolchekAchievement is { } secret)
        {
            int idx = list.FindIndex(item => string.Equals(item.Code, secret.Code, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0)
                list[idx] = secret;
            else
                list.Add(secret);
        }
        return AchievementPresentation.Sort(list);
    }

    private async void RefreshAchievements()
    {
        _achievementsRequest?.Cancel();
        var request = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        _achievementsRequest = request;
        SetRoomMessage("Загружаем достижения…");

        IReadOnlyList<AchievementUnlockedEvent>? items = null;
        string? error = null;
        try
        {
            var auth = await _networkClient.AuthenticateGuestAsync(_playerName, request.Token);
            if (auth.Ok)
                items = await _networkClient.GetMyAchievementsAsync(request.Token);
            else
                error = auth.Error ?? "Не удалось подключиться к серверу.";
        }
        catch (OperationCanceledException)
        {
            error = "Сервер не ответил вовремя. Попробуйте обновить.";
        }
        catch (Exception)
        {
            error = "Не удалось загрузить список достижений.";
        }

        _menuUpdates.Enqueue(() =>
        {
            try
            {
                if (_achievementsRequest != request) return;
                _achievementsRequest = null;
                if (items is not null)
                {
                    _listedAchievements = MergeLocalAchievements(items);
                    _achievementPage = 0;
                }
                else
                {
                    _listedAchievements = MergeLocalAchievements(_listedAchievements);
                }
                SetRoomMessage(error ?? "", error is not null);
            }
            finally
            {
                request.Dispose();
            }
        });
    }

    private void ApplyLiveAchievementUnlock(AchievementUnlockedEvent unlocked)
    {
        var list = _listedAchievements.ToList();
        int idx = list.FindIndex(item => string.Equals(item.Code, unlocked.Code, StringComparison.OrdinalIgnoreCase));
        if (idx >= 0)
            list[idx] = unlocked;
        else
            list.Add(unlocked);

        _listedAchievements = MergeLocalAchievements(list);
        if (_appState == AppState.MainMenu && _roomPage == RoomPage.Achievements)
            BuildRoomPage();
    }

    private void BuildAchievementsPage(Panel root)
    {
        // Frame stays cleanly to the right of the top-left Back button (24..244).
        RoomFrame(root, new Rectangle(260, 56, 1152, 838), "Достижения");

        // Filter buttons (All / Unlocked / In Progress)
        string[] filters = { "Все", "Полученные", "В процессе" };
        int[] filterWidths = { 128, 192, 186 };
        int filterX = 332;
        for (int i = 0; i < filters.Length; i++)
        {
            int filter = i;
            int width = filterWidths[i];
            RoomButton(root, new Rectangle(filterX, 166, width, 56), filters[i], () =>
            {
                _achievementFilter = filter;
                _achievementPage = 0;
                BuildRoomPage();
            }, !_roomBusy, _achievementFilter == i, size: 26);
            filterX += width + 8;
        }

        // Overall progress summary + Minecraft-style completion bar
        int totalCount = _listedAchievements.Count;
        int unlockedCount = _listedAchievements.Count(a => a.IsUnlocked);
        var summaryBox = new Rectangle(868, 164, 282, 60);
        RoomPlace(root, new Panel
        {
            Background = new SolidBrush(new Color(26, 23, 21)),
            Border = new SolidBrush(unlockedCount > 0 && unlockedCount == totalCount ? RoomGold : RoomLine),
            BorderThickness = new Thickness(S(2))
        }, summaryBox);

        string summaryText = totalCount > 0
            ? $"Получено: {unlockedCount} / {totalCount}"
            : "Получено: —";
        RoomText(root, summaryText, new Rectangle(summaryBox.X + 10, summaryBox.Y + 3, summaryBox.Width - 20, 32),
            23, true, unlockedCount > 0 && unlockedCount == totalCount ? new Color(255, 224, 118) : RoomInk);

        DrawAchievementProgressBar(root, new Rectangle(summaryBox.X + 16, summaryBox.Y + 40, summaryBox.Width - 32, 11),
            unlockedCount, Math.Max(1, totalCount), unlockedCount > 0 && unlockedCount == totalCount);

        // Refresh button
        RoomButton(root, new Rectangle(1162, 166, 178, 56), "Обновить", RefreshAchievements,
            !_roomBusy && _achievementsRequest is null, size: 26);

        RoomRule(root, new Rectangle(332, 234, 1008, 2));

        // Filtered achievements list
        var filtered = _achievementFilter switch
        {
            1 => _listedAchievements.Where(a => a.IsUnlocked).ToArray(),
            2 => _listedAchievements.Where(a => !a.IsUnlocked).ToArray(),
            _ => _listedAchievements.ToArray()
        };

        int pages = Math.Max(1, (filtered.Length + AchievementRowsPerPage - 1) / AchievementRowsPerPage);
        _achievementPage = Math.Clamp(_achievementPage, 0, pages - 1);

        if (filtered.Length == 0)
        {
            string empty = _achievementsRequest is not null
                ? "Загружаем достижения…"
                : _listedAchievements.Count == 0
                    ? "Достижения пока не загружены"
                    : _achievementFilter == 1
                        ? "Пока нет полученных достижений"
                        : "Все достижения уже получены!";
            RoomText(root, empty, new Rectangle(332, 396, 1008, 90), 36, true, RoomMuted);
        }
        else
        {
            int start = _achievementPage * AchievementRowsPerPage;
            int visible = Math.Min(AchievementRowsPerPage, filtered.Length - start);
            for (int i = 0; i < visible; i++)
            {
                var item = filtered[start + i];
                int y = 246 + i * 118;
                DrawAchievementRow(root, item, new Rectangle(332, y, 1008, 108));
            }
        }

        // Pagination (inside dark panel interior)
        if (pages > 1)
        {
            RoomButton(root, new Rectangle(678, 722, 104, 48), "‹", () =>
            {
                _achievementPage--;
                BuildRoomPage();
            }, !_roomBusy && _achievementPage > 0, size: 30);

            RoomText(root, $"{_achievementPage + 1} / {pages}", new Rectangle(788, 722, 96, 48), 26);

            RoomButton(root, new Rectangle(890, 722, 104, 48), "›", () =>
            {
                _achievementPage++;
                BuildRoomPage();
            }, !_roomBusy && _achievementPage + 1 < pages, size: 30);
        }

        // Footer hint / status cleanly inside the bottom of the dark panel, well above the wooden border.
        string footerHint = !_networkClient.IsSignedInToAccount
            ? "Войдите в аккаунт в главном меню, чтобы достижения сохранялись между запусками."
            : "";
        string footerText = _roomMessage.Length > 0 ? _roomMessage : footerHint;
        if (footerText.Length > 0)
        {
            RoomText(root, footerText, new Rectangle(342, 778, 988, 34), 22, true,
                _roomMessage.Length > 0 && _roomMessageError ? new Color(255, 164, 135) : RoomMuted);
        }
    }

    private void DrawAchievementRow(Panel root, AchievementUnlockedEvent item, Rectangle bounds)
    {
        var visual = AchievementPresentation.Describe(item);
        bool unlocked = item.IsUnlocked;
        bool secret = visual.IsSecret;
        int target = Math.Max(1, item.TargetCount);
        int current = Math.Clamp(item.CurrentCount, 0, target);

        Color cardBg = unlocked
            ? (secret ? new Color(44, 30, 54) : new Color(46, 39, 30))
            : new Color(30, 27, 25);
        Color cardBorder = unlocked
            ? (secret ? new Color(204, 128, 255) : RoomGold)
            : RoomLine;
        Color stripeColor = unlocked
            ? (secret ? new Color(214, 140, 255) : new Color(132, 208, 90))
            : new Color(92, 80, 68);
        Color badgeBg = unlocked
            ? (secret ? new Color(64, 34, 84) : new Color(76, 56, 26))
            : new Color(21, 19, 18);
        Color badgeBorder = unlocked
            ? (secret ? new Color(224, 152, 255) : new Color(255, 214, 112))
            : new Color(96, 86, 76);
        Color titleColor = unlocked
            ? (secret ? new Color(236, 178, 255) : new Color(255, 224, 118))
            : RoomInk;

        // Minecraft-style dark obsidian / warm gilded card
        RoomPlace(root, new Panel
        {
            Background = new SolidBrush(Color.Black * 0.35f)
        }, new Rectangle(bounds.X + 4, bounds.Y + 4, bounds.Width, bounds.Height));

        RoomPlace(root, new Panel
        {
            Background = new SolidBrush(cardBg),
            Border = new SolidBrush(cardBorder),
            BorderThickness = new Thickness(S(unlocked ? 3 : 2))
        }, bounds);

        // Left status accent stripe
        RoomPlace(root, new Panel
        {
            Background = new SolidBrush(stripeColor)
        }, new Rectangle(bounds.X + 3, bounds.Y + 3, 7, bounds.Height - 6));

        // Minecraft-style square framed icon badge
        var badgeRect = new Rectangle(bounds.X + 22, bounds.Y + 14, 80, 80);
        RoomPlace(root, new Panel
        {
            Background = new SolidBrush(badgeBg),
            Border = new SolidBrush(badgeBorder),
            BorderThickness = new Thickness(S(unlocked ? 3 : 2))
        }, badgeRect);

        // Inner dark bevel inside icon tile
        RoomPlace(root, new Panel
        {
            Background = new SolidBrush(Color.Black * (unlocked ? 0.20f : 0.42f))
        }, new Rectangle(badgeRect.X + 5, badgeRect.Y + 5, badgeRect.Width - 10, badgeRect.Height - 10));

        string iconKey = _roomArt.ContainsKey(visual.RoomIconKey) ? visual.RoomIconKey : "ach-spear";
        RoomPlace(root, new Image
        {
            Renderable = RoomTexture(iconKey),
            Color = unlocked ? Color.White : new Color(156, 148, 140) * 0.72f
        }, new Rectangle(badgeRect.X + 11, badgeRect.Y + 11, 58, 58));

        // Title + description + progress bar
        int textX = bounds.X + 120;
        int textWidth = bounds.Width - 332;

        RoomText(root, visual.Title, new Rectangle(textX + 1, bounds.Y + 11, textWidth, 34),
            29, false, Color.Black * 0.65f);
        RoomText(root, visual.Title, new Rectangle(textX, bounds.Y + 9, textWidth, 34),
            29, false, titleColor);

        RoomText(root, visual.Description, new Rectangle(textX, bounds.Y + 42, textWidth, 30),
            22, false, unlocked ? new Color(224, 210, 184) : RoomMuted);

        DrawAchievementProgressBar(root, new Rectangle(textX, bounds.Y + 78, textWidth - 16, 15),
            unlocked ? target : current, target, unlocked, secret);

        // Right status pill & date/counter
        var statusArea = new Rectangle(bounds.Right - 196, bounds.Y + 15, 180, 78);
        if (unlocked)
        {
            RoomPlace(root, new Panel
            {
                Background = new SolidBrush(secret ? new Color(72, 38, 96) : new Color(49, 78, 36)),
                Border = new SolidBrush(secret ? new Color(214, 140, 255) : new Color(142, 216, 102)),
                BorderThickness = new Thickness(S(2))
            }, new Rectangle(statusArea.X, statusArea.Y + 2, statusArea.Width, 40));

            RoomText(root, secret ? "Секретное" : "Получено",
                new Rectangle(statusArea.X, statusArea.Y + 2, statusArea.Width, 40),
                23, true, secret ? new Color(244, 214, 255) : new Color(224, 250, 196));

            string dateText = item.UnlockedAt is DateTime dt
                ? dt.ToLocalTime().ToString("dd.MM.yyyy")
                : $"{target} / {target}";
            RoomText(root, dateText, new Rectangle(statusArea.X, statusArea.Y + 48, statusArea.Width, 26),
                20, true, secret ? new Color(220, 168, 255) : RoomGold);
        }
        else
        {
            RoomPlace(root, new Panel
            {
                Background = new SolidBrush(new Color(23, 20, 19)),
                Border = new SolidBrush(RoomLine),
                BorderThickness = new Thickness(S(2))
            }, new Rectangle(statusArea.X, statusArea.Y + 2, statusArea.Width, 40));

            RoomText(root, $"{current} / {target}", new Rectangle(statusArea.X, statusArea.Y + 2, statusArea.Width, 40),
                25, true, current > 0 ? RoomInk : RoomMuted);

            RoomText(root, current > 0 ? "В процессе" : "Закрыто",
                new Rectangle(statusArea.X, statusArea.Y + 48, statusArea.Width, 26),
                19, true, RoomMuted);
        }
    }

    private void DrawAchievementProgressBar(Panel root, Rectangle bounds, int current, int target, bool unlocked, bool secret = false)
    {
        RoomPlace(root, new Panel
        {
            Background = new SolidBrush(new Color(18, 16, 15)),
            Border = new SolidBrush(new Color(88, 74, 60)),
            BorderThickness = new Thickness(S(1))
        }, bounds);

        float ratio = target > 0 ? Math.Clamp((float)current / target, 0f, 1f) : 0f;
        int innerWidth = Math.Max(0, bounds.Width - 4);
        int fillWidth = (int)MathF.Round(innerWidth * ratio);
        if (fillWidth <= 0) return;

        Color fillColor = unlocked
            ? (secret ? new Color(188, 112, 244) : new Color(116, 196, 78))
            : RoomGold;
        Color highlightColor = unlocked
            ? (secret ? new Color(232, 184, 255) : new Color(172, 236, 134))
            : new Color(255, 226, 142);

        RoomPlace(root, new Panel
        {
            Background = new SolidBrush(fillColor)
        }, new Rectangle(bounds.X + 2, bounds.Y + 2, fillWidth, Math.Max(1, bounds.Height - 4)));

        if (bounds.Height >= 10)
        {
            RoomPlace(root, new Panel
            {
                Background = new SolidBrush(highlightColor * 0.65f)
            }, new Rectangle(bounds.X + 2, bounds.Y + 2, fillWidth, 3));
        }
    }
}
