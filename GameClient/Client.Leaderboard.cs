using Microsoft.Xna.Framework;
using Myra.Graphics2D;
using Myra.Graphics2D.Brushes;
using Myra.Graphics2D.UI;

namespace GameClient;

public partial class Client
{
    private const int LeaderboardRowsPerPage = 7;
    private const int LeaderboardFetchLimit = 100;

    private IReadOnlyList<LeaderboardEntry> _leaderboardEntries = Array.Empty<LeaderboardEntry>();
    private CancellationTokenSource? _leaderboardRequest;
    private int _leaderboardSort; // 0 = Wins, 1 = WinRate, 2 = WinStreak
    private int _leaderboardPage;

    private void OpenLeaderboard()
    {
        _leaderboardSort = 0;
        _leaderboardPage = 0;
        OpenRoomPage(RoomPage.Leaderboard);
        RefreshLeaderboard();
    }

    private void CancelLeaderboardRequest()
    {
        _leaderboardRequest?.Cancel();
        _leaderboardRequest = null;
    }

    private async void RefreshLeaderboard()
    {
        _leaderboardRequest?.Cancel();
        var request = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        _leaderboardRequest = request;
        SetRoomMessage("Загружаем таблицу лидеров…");

        IReadOnlyList<LeaderboardEntry>? entries = null;
        string? error = null;
        try
        {
            var auth = await _networkClient.AuthenticateGuestAsync(_playerName, request.Token);
            if (auth.Ok)
                entries = await _networkClient.GetLeaderboardAsync(LeaderboardFetchLimit, request.Token);
            else
                error = auth.Error ?? "Не удалось подключиться к серверу.";
        }
        catch (OperationCanceledException)
        {
            error = "Сервер не ответил вовремя. Попробуйте обновить.";
        }
        catch (Exception)
        {
            error = "Не удалось загрузить таблицу лидеров.";
        }

        _menuUpdates.Enqueue(() =>
        {
            try
            {
                if (_leaderboardRequest != request) return;
                _leaderboardRequest = null;
                if (entries is not null)
                {
                    _leaderboardEntries = entries;
                    _leaderboardPage = 0;
                }
                SetRoomMessage(error ?? "", error is not null);
            }
            finally
            {
                request.Dispose();
            }
        });
    }

    private static float CalculateWinRate(LeaderboardEntry entry) =>
        entry.TotalGames > 0 ? (float)entry.Wins / entry.TotalGames : 0f;

    private LeaderboardEntry[] GetSortedLeaderboard() => _leaderboardSort switch
    {
        1 => _leaderboardEntries
            .OrderByDescending(CalculateWinRate)
            .ThenByDescending(e => e.Wins)
            .ThenBy(e => e.Losses)
            .ThenBy(e => e.Username, StringComparer.OrdinalIgnoreCase)
            .ToArray(),
        2 => _leaderboardEntries
            .OrderByDescending(e => e.CurrentWinStreak)
            .ThenByDescending(e => e.Wins)
            .ThenBy(e => e.Losses)
            .ThenBy(e => e.Username, StringComparer.OrdinalIgnoreCase)
            .ToArray(),
        _ => _leaderboardEntries
            .OrderByDescending(e => e.Wins)
            .ThenBy(e => e.Losses)
            .ThenByDescending(e => e.CurrentWinStreak)
            .ThenBy(e => e.Username, StringComparer.OrdinalIgnoreCase)
            .ToArray()
    };

    private void BuildLeaderboardPage(Panel root)
    {
        // Frame stays cleanly to the right of the top-left Back button (24..244).
        RoomFrame(root, new Rectangle(260, 56, 1152, 838), "Таблица лидеров");

        // Sort mode buttons
        string[] sorts = { "По победам", "Винрейт", "Серия" };
        int[] sortWidths = { 188, 152, 136 };
        int sortX = 332;
        for (int i = 0; i < sorts.Length; i++)
        {
            int sort = i;
            int width = sortWidths[i];
            RoomButton(root, new Rectangle(sortX, 166, width, 56), sorts[i], () =>
            {
                _leaderboardSort = sort;
                _leaderboardPage = 0;
                BuildRoomPage();
            }, !_roomBusy, _leaderboardSort == i, size: 25);
            sortX += width + 8;
        }

        var sorted = GetSortedLeaderboard();
        string? myUsername = _networkClient.AuthenticatedUsername;
        int myRank = !string.IsNullOrWhiteSpace(myUsername)
            ? Array.FindIndex(sorted, e => string.Equals(e.Username, myUsername, StringComparison.OrdinalIgnoreCase)) + 1
            : 0;

        // Player rank summary box
        var summaryBox = new Rectangle(838, 164, 312, 60);
        RoomPlace(root, new Panel
        {
            Background = new SolidBrush(new Color(26, 23, 21)),
            Border = new SolidBrush(myRank is >= 1 and <= 3 ? RoomGold : RoomLine),
            BorderThickness = new Thickness(S(2))
        }, summaryBox);

        string rankHeadline = myRank > 0
            ? $"Ваше место: #{myRank}"
            : sorted.Length > 0 ? "Вы пока вне рейтинга" : "Рейтинг пуст";
        string rankSub = sorted.Length > 0
            ? $"Игроков в таблице: {sorted.Length}"
            : "Завершите партию для записи";
        RoomText(root, rankHeadline, new Rectangle(summaryBox.X + 10, summaryBox.Y + 4, summaryBox.Width - 20, 30),
            23, true, myRank is >= 1 and <= 3 ? new Color(255, 224, 118) : RoomInk);
        RoomText(root, rankSub, new Rectangle(summaryBox.X + 10, summaryBox.Y + 33, summaryBox.Width - 20, 22),
            18, true, RoomMuted);

        // Refresh button
        RoomButton(root, new Rectangle(1162, 166, 178, 56), "Обновить", RefreshLeaderboard,
            !_roomBusy && _leaderboardRequest is null, size: 26);

        // Column headers
        RoomText(root, "#", new Rectangle(336, 236, 82, 34), 23, true, RoomMuted);
        RoomText(root, "Игрок", new Rectangle(428, 236, 326, 34), 23, false, RoomMuted);
        RoomText(root, "Победы", new Rectangle(762, 236, 110, 34), 23, true, RoomMuted);
        RoomText(root, "Игры", new Rectangle(876, 236, 94, 34), 23, true, RoomMuted);
        RoomText(root, "Пораж.", new Rectangle(974, 236, 106, 34), 23, true, RoomMuted);
        RoomText(root, "Винрейт", new Rectangle(1084, 236, 132, 34), 23, true, RoomMuted);
        RoomText(root, "Серия", new Rectangle(1220, 236, 116, 34), 23, true, RoomMuted);
        RoomRule(root, new Rectangle(332, 274, 1008, 2));

        int pages = Math.Max(1, (sorted.Length + LeaderboardRowsPerPage - 1) / LeaderboardRowsPerPage);
        _leaderboardPage = Math.Clamp(_leaderboardPage, 0, pages - 1);

        if (sorted.Length == 0)
        {
            string empty = _leaderboardRequest is not null
                ? "Загружаем таблицу лидеров…"
                : "Пока нет завершённых партий";
            RoomText(root, empty, new Rectangle(332, 412, 1008, 86), 36, true, RoomMuted);
        }
        else
        {
            int start = _leaderboardPage * LeaderboardRowsPerPage;
            int visible = Math.Min(LeaderboardRowsPerPage, sorted.Length - start);
            for (int i = 0; i < visible; i++)
            {
                int rank = start + i + 1;
                var entry = sorted[start + i];
                bool isMe = !string.IsNullOrWhiteSpace(myUsername) &&
                            string.Equals(entry.Username, myUsername, StringComparison.OrdinalIgnoreCase);
                int y = 286 + i * 60;
                DrawLeaderboardRow(root, entry, rank, isMe, new Rectangle(332, y, 1008, 52));
            }
        }

        // Pagination
        if (pages > 1)
        {
            RoomButton(root, new Rectangle(678, 720, 104, 48), "‹", () =>
            {
                _leaderboardPage--;
                BuildRoomPage();
            }, !_roomBusy && _leaderboardPage > 0, size: 30);

            RoomText(root, $"{_leaderboardPage + 1} / {pages}", new Rectangle(788, 720, 96, 48), 26);

            RoomButton(root, new Rectangle(890, 720, 104, 48), "›", () =>
            {
                _leaderboardPage++;
                BuildRoomPage();
            }, !_roomBusy && _leaderboardPage + 1 < pages, size: 30);
        }

        // Footer hint / status cleanly inside the bottom of the dark panel.
        string footerHint = !_networkClient.IsSignedInToAccount
            ? "Войдите в аккаунт в главном меню, чтобы ваши победы сохранялись в рейтинге."
            : sorted.Length == 0 ? "Сыграйте и завершите партию, чтобы попасть в таблицу лидеров." : "";
        string footerText = _roomMessage.Length > 0 ? _roomMessage : footerHint;
        if (footerText.Length > 0)
        {
            RoomText(root, footerText, new Rectangle(342, 776, 988, 34), 22, true,
                _roomMessage.Length > 0 && _roomMessageError ? new Color(255, 164, 135) : RoomMuted);
        }
    }

    private void DrawLeaderboardRow(Panel root, LeaderboardEntry entry, int rank, bool isMe, Rectangle bounds)
    {
        Color rowBg = isMe
            ? new Color(54, 44, 30)
            : rank switch
            {
                1 => new Color(46, 39, 26),
                2 => new Color(38, 37, 36),
                3 => new Color(42, 33, 27),
                _ => new Color(30, 27, 25)
            };

        Color rowBorder = isMe
            ? new Color(255, 214, 112)
            : rank switch
            {
                1 => RoomGold,
                2 => new Color(176, 184, 192),
                3 => new Color(188, 128, 86),
                _ => RoomLine
            };

        Color rankBadgeBg = rank switch
        {
            1 => new Color(118, 84, 24),
            2 => new Color(76, 82, 88),
            3 => new Color(92, 56, 34),
            _ => new Color(24, 21, 20)
        };

        Color rankTextColor = rank switch
        {
            1 => new Color(255, 232, 138),
            2 => new Color(232, 238, 244),
            3 => new Color(238, 184, 136),
            _ => RoomMuted
        };

        // Subtle drop shadow + row card
        RoomPlace(root, new Panel
        {
            Background = new SolidBrush(Color.Black * 0.30f)
        }, new Rectangle(bounds.X + 3, bounds.Y + 3, bounds.Width, bounds.Height));

        RoomPlace(root, new Panel
        {
            Background = new SolidBrush(rowBg),
            Border = new SolidBrush(rowBorder),
            BorderThickness = new Thickness(S(isMe || rank <= 3 ? 2 : 1))
        }, bounds);

        // Left podium / self accent stripe
        if (isMe || rank <= 3)
        {
            RoomPlace(root, new Panel
            {
                Background = new SolidBrush(rowBorder)
            }, new Rectangle(bounds.X + 2, bounds.Y + 2, 5, bounds.Height - 4));
        }

        // Rank badge
        var badgeRect = new Rectangle(bounds.X + 16, bounds.Y + 8, 60, 36);
        RoomPlace(root, new Panel
        {
            Background = new SolidBrush(rankBadgeBg),
            Border = new SolidBrush(rank <= 3 ? rowBorder : RoomLine),
            BorderThickness = new Thickness(S(1))
        }, badgeRect);
        RoomText(root, $"#{rank}", badgeRect, 23, true, rankTextColor);

        // Player name
        string displayName = isMe ? $"{entry.Username} · Вы" : entry.Username;
        RoomText(root, displayName, new Rectangle(bounds.X + 96, bounds.Y + 4, 326, 44), 26, false,
            isMe ? new Color(255, 224, 118) : RoomInk);

        // Stats columns
        RoomText(root, entry.Wins.ToString(), new Rectangle(bounds.X + 430, bounds.Y + 4, 110, 44), 26, true,
            entry.Wins > 0 ? new Color(164, 226, 126) : RoomMuted);
        RoomText(root, entry.TotalGames.ToString(), new Rectangle(bounds.X + 544, bounds.Y + 4, 94, 44), 24, true, RoomInk);
        RoomText(root, entry.Losses.ToString(), new Rectangle(bounds.X + 642, bounds.Y + 4, 106, 44), 24, true, RoomMuted);

        // Win rate + mini bar
        int winRatePct = entry.TotalGames > 0 ? (int)MathF.Round(CalculateWinRate(entry) * 100f) : 0;
        string winRateText = entry.TotalGames > 0 ? $"{winRatePct}%" : "—";
        RoomText(root, winRateText, new Rectangle(bounds.X + 752, bounds.Y + 3, 132, 30), 22, true,
            winRatePct >= 50 && entry.TotalGames > 0 ? new Color(255, 224, 118) : RoomInk);
        DrawAchievementProgressBar(root, new Rectangle(bounds.X + 772, bounds.Y + 35, 92, 8),
            entry.Wins, Math.Max(1, entry.TotalGames), entry.TotalGames > 0 && winRatePct >= 50);

        // Current win streak
        string streakText = entry.CurrentWinStreak > 0 ? $"×{entry.CurrentWinStreak}" : "—";
        RoomText(root, streakText, new Rectangle(bounds.X + 888, bounds.Y + 4, 116, 44), 25, true,
            entry.CurrentWinStreak >= 3 ? new Color(255, 214, 108) : entry.CurrentWinStreak > 0 ? RoomInk : RoomMuted);
    }
}
