using GameDomain.Friendship;
using Microsoft.AspNetCore.SignalR;
using WebAPI.API;

namespace GameServer;

public static class FriendGroups
{
    public static string For(Guid userId) => $"user-{userId}";
}


sealed class FriendNotifier : IFriendNotifier
{
    private readonly IHubContext<GameHub> _hub;
    private readonly IFriendshipStore _store;
    private readonly IPresenceService _presence;

    public FriendNotifier(IHubContext<GameHub> hub, IFriendshipStore store, IPresenceService presence)
    {
        _hub = hub;
        _store = store;
        _presence = presence;
    }

    public Task RequestReceivedAsync(Guid toUserId, FriendRequestDto request) =>
        _hub.Clients.Group(FriendGroups.For(toUserId)).SendAsync("FriendRequestReceived", request);

    public Task RequestAcceptedAsync(Guid toUserId, FriendDto newFriend) =>
        _hub.Clients.Group(FriendGroups.For(toUserId)).SendAsync("FriendRequestAccepted", newFriend);

    public Task FriendRemovedAsync(Guid toUserId, Guid removedByUserId) =>
        _hub.Clients.Group(FriendGroups.For(toUserId)).SendAsync("FriendRemoved", removedByUserId);

    public async Task StatusChangedAsync(Guid userId)
    {
        var links = await _store.GetAcceptedAsync(userId);
        var groups = links
            .Select(f => FriendGroups.For(f.RequesterId == userId ? f.AddresseeId : f.RequesterId))
            .ToList();

        if (groups.Count == 0) return;

        var dto = new FriendStatusChangedDto(userId, _presence.GetStatus(userId));
        await _hub.Clients.Groups(groups).SendAsync("FriendStatusChanged", dto);
    }
    
    public Task LobbyInviteAsync(Guid toUserId, LobbyInviteDto dto) =>
        _hub.Clients.Group(FriendGroups.For(toUserId)).SendAsync("LobbyInviteReceived", dto);
}