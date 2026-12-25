using Microsoft.Xna.Framework;
using Myra.Graphics2D;
using Myra.Graphics2D.UI;

namespace GameClient;

public partial class Client
{
    private TextBox? _accountLoginInput;
    private TextBox? _accountPasswordInput;
    private string _accountLoginDraft = "";

    // private void DrawHomeAccount(Panel root)
    // {
    //     // if (_networkClient.IsSignedInToAccount)
    //     // {
    //     //     RoomText(root, _networkClient.AuthenticatedUsername ?? "", new Rectangle(1020, 27, 316, 62), 31);
    //     //     RoomButton(root, new Rectangle(1345, 27, 293, 62), "Выйти из аккаунта", SignOutFromHome,
    //     //         !_roomBusy, size: 28);
    //     //     return;
    //     // }
    //
    //     if (_networkClient.IsSignedInToAccount)
    //     {
    //         RoomText(root, _networkClient.AuthenticatedUsername ?? "", new Rectangle(1020, 27, 316, 62), 31);
    //         RoomButton(root, new Rectangle(1345, 27, 293, 62), "Выйти из аккаунта", SignOutFromHome,
    //             !_roomBusy, size: 28);
    //
    //         var requests = new Rectangle(1345, 97, 293, 62);   // сразу под «Выйти из аккаунта»
    //         RoomButton(root, requests, "Заявки", () => OpenRoomPage(RoomPage.Requests), !_roomBusy, size: 28);
    //         RoomBadge(root, requests, _friendRequests.Count);
    //         return;
    //     }
    //     
    //     
    //     RoomButton(root, new Rectangle(1152, 27, 220, 62), "Войти", () => OpenRoomPage(RoomPage.AccountLogin),
    //         !_roomBusy, size: 30);
    //     RoomButton(root, new Rectangle(1381, 27, 257, 62), "Регистрация", () => OpenRoomPage(RoomPage.Registration),
    //         !_roomBusy, true, size: 30);
    // }

    private void DrawHomeAccount(Panel root)
    {
        Rectangle search;
        if (_networkClient.IsSignedInToAccount)
        {
            RoomText(root, _networkClient.AuthenticatedUsername ?? "", new Rectangle(1020, 27, 316, 62), 31);
            RoomButton(root, new Rectangle(1345, 27, 293, 62), "Выйти из аккаунта", SignOutFromHome,
                !_roomBusy, size: 28);

            search = new Rectangle(1345, 97, 293, 62);
            var requests = new Rectangle(1345, 167, 293, 62);
            RoomButton(root, requests, "Заявки", () => OpenRoomPage(RoomPage.Requests), !_roomBusy, size: 28);
            RoomBadge(root, requests, _friendRequests.Count);
        }
        else
        {
            RoomButton(root, new Rectangle(1152, 27, 220, 62), "Войти", () => OpenRoomPage(RoomPage.AccountLogin),
                !_roomBusy, size: 30);
            RoomButton(root, new Rectangle(1381, 27, 257, 62), "Регистрация", () => OpenRoomPage(RoomPage.Registration),
                !_roomBusy, true, size: 30);

            //search = new Rectangle(1152, 97, 486, 62);   // под «Войти» и «Регистрация» на всю их ширину
            //search = new Rectangle(1152, 97, 220, 62);
            search = new Rectangle(1381, 97, 257, 62);
        }

        //RoomButton(root, search, "Поиск друзей", OpenFriendSearch, !_roomBusy, size: 28);
        // RoomButton(root, search, "Поиск друзей", OpenFriendSearch, !_roomBusy,
        //     size: _networkClient.IsSignedInToAccount ? 28 : 24);
        RoomButton(root, search, "Поиск друзей", OpenFriendSearch, !_roomBusy,
            size: _networkClient.IsSignedInToAccount ? 28 : 26);
    }

    private void OpenFriendSearch()
    {
        _searchResults.Clear();
        _searchQueryDraft = "";
        OpenRoomPage(RoomPage.AddFriend);
    }
    
    
    private void BuildAccountForm(Panel root, bool register)
    {
        RoomFrame(root, new Rectangle(335, 83, 1002, 785), register ? "Регистрация" : "Вход в аккаунт");

        RoomText(root, "Логин", new Rectangle(470, 240, 736, 48), 37, false);
        var login = RoomInput(root, new TextBox(), new Rectangle(470, 292, 736, 73),
            _accountLoginDraft, "", !_roomBusy);
        _accountLoginInput = login;

        RoomText(root, "Пароль", new Rectangle(470, 397, 736, 48), 37, false);
        var password = RoomInput(root, new TextBox { PasswordField = true }, new Rectangle(470, 449, 736, 73),
            "", "", !_roomBusy);
        password.Padding = new Thickness(password.Padding.Left, password.Padding.Top, S(158), password.Padding.Bottom);
        _accountPasswordInput = password;

        Label? visibilityCaption = null;
        var visibility = RoomButton(root, new Rectangle(1050, 459, 145, 53), "Показать", () =>
        {
            password.PasswordField = !password.PasswordField;
            _roomDesktop.FocusedKeyboardWidget = password;
            if (visibilityCaption is not null)
                visibilityCaption.Text = password.PasswordField ? "Показать" : "Скрыть";
        }, !_roomBusy, size: 25);
        visibilityCaption = visibility.Content as Label;

        RoomNotice(root, new Rectangle(448, 538, 776, 53));
        var submit = RoomButton(root, new Rectangle(461, 612, 754, 93),
            register ? "Создать аккаунт" : "Войти", SubmitAccountForm, false, true, size: 45);
        login.TextChanged += (_, e) =>
        {
            _accountLoginDraft = e.NewValue;
            SyncSubmit();
        };
        password.TextChanged += (_, _) => SyncSubmit();

        string link = register ? "Уже есть аккаунт? Войти" : "Нет аккаунта? Зарегистрироваться";
        var switchPage = new Button
        {
            Enabled = !_roomBusy,
            Background = null,
            OverBackground = null,
            PressedBackground = null,
            DisabledBackground = null,
            Content = MakeRoomLabel(link, 32, true, RoomInk)
        };
        if (switchPage.Content is Label switchLabel)
        {
            switchLabel.HorizontalAlignment = HorizontalAlignment.Center;
            switchLabel.VerticalAlignment = VerticalAlignment.Center;
            switchLabel.OverTextColor = RoomGold;
        }
        switchPage.Click += (_, _) => _menuUpdates.Enqueue(() =>
            OpenRoomPage(register ? RoomPage.AccountLogin : RoomPage.Registration));
        RoomPlace(root, switchPage, new Rectangle(470, 728, 736, 60));

        void SyncSubmit()
        {
            submit.Enabled = !_roomBusy && !string.IsNullOrWhiteSpace(login.Text) && password.Text.Length > 0;
            submit.Opacity = submit.Enabled ? 1f : .52f;
        }
    }

    private void SubmitAccountForm()
    {
        if (_roomBusy || _isConnected ||
            _roomPage is not (RoomPage.Registration or RoomPage.AccountLogin))
            return;

        string? username = _accountLoginInput?.Text.Trim();
        string? password = _accountPasswordInput?.Text;
        if (string.IsNullOrEmpty(username) || string.IsNullOrEmpty(password)) return;

        bool register = _roomPage == RoomPage.Registration;
        _ = RunRoomRequest(register ? "Создаём аккаунт…" : "Входим в аккаунт…", async () =>
        {
            var result = register ? await _networkClient.RegisterAccountAsync(username, password)
                : await _networkClient.SignInAsync(username, password);
            return result.Ok ? null : result.Error ?? "Не удалось войти в аккаунт.";
        }, () =>
        {
            ClearSocialData();
            _listedAchievements = Array.Empty<AchievementUnlockedEvent>();
            OpenRoomPage(RoomPage.Home);
            SetRoomMessage(register ? "Аккаунт создан." : "Вы вошли в аккаунт.");
        });
    }

    private void SignOutFromHome()
    {
        if (_isConnected) return;
        _ = RunRoomRequest("Выходим из аккаунта…", async () =>
        {
            var result = await _networkClient.SignOutAsync();
            return result.Ok ? null : result.Error ?? "Не удалось выйти из аккаунта.";
        }, () =>
        {
            ClearSocialData();
            _accountLoginDraft = "";
            _listedRooms = Array.Empty<RoomListing>();
            _listedAchievements = Array.Empty<AchievementUnlockedEvent>();
            SetRoomMessage("Вы вышли из аккаунта.");
        });
    }

    private void ClearSocialData()
    {
        _lobbyInvites.Clear();
        _friendRequests.Clear();
        _myFriends.Clear();
        _searchResults.Clear();
        _searchQueryDraft = "";
    }

    private void QueueSocialUpdate(CancellationToken account, Action update) =>
        _menuUpdates.Enqueue(() =>
        {
            if (!account.IsCancellationRequested) update();
        });
}
