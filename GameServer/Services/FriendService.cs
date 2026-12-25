using GameDomain.Friendship;

namespace GameServer;

public class FriendService : IFriendService
{
    private readonly IFriendshipStore _store;
    private readonly IGameStore _games;
    private readonly IFriendNotifier _notifier;
    private readonly IPresenceService _presence;
    private readonly ILogger<FriendService> _logger;

    public FriendService(IFriendshipStore store, IFriendNotifier notifier,
        IPresenceService presence, ILogger<FriendService> logger, IGameStore games)
    {
        _store = store;
        _games = games;
        _notifier = notifier;
        _presence = presence;
        _logger = logger;
    }

    public async Task<List<UserSearchResultDto>> SearchAsync(Guid userId, string query)
    {
        _logger.LogWarning("Search by {User}: '{Query}'", userId, query);
      var users = await _store.SearchUsersAsync(query, userId, 20);
        var result = new List<UserSearchResultDto>();
        foreach (var user in users)
        {
            var link = await _store.FindAnyBetweenAsync(userId, user.Id);
            result.Add(new UserSearchResultDto(user.Id, user.Username, GetRelation(userId, link)));
        }
        return result;
    }

    public async Task SendRequestAsync(Guid userId, Guid targetId)
    {
        if (userId == targetId)
        {
            throw new FriendException("You cannot add yourself.");
        }

        var existing = await _store.FindAnyBetweenAsync(userId, targetId);
        if (existing != null)
        {
            if (existing.Status == FriendshipStatus.Accepted)
            {
                throw new FriendException("You are already friends.");
            }
            if (existing.RequesterId == userId)
            {
                throw new FriendException("Request already sent.");
            }
            await AcceptRequestAsync(userId, existing.Id);
            return;
        }
        var friendship = new Friendship
        {
            Id = Guid.NewGuid(),
            RequesterId = userId,
            AddresseeId = targetId,
            Status = FriendshipStatus.Pending,
            CreatedAt = DateTime.UtcNow
        };
        await _store.AddAsync(friendship);
        _logger.LogInformation($"Friend request {friendship.Id}: {userId} -> {targetId}");
        var namesDict = await _store.GetUsernamesAsync(new[] { userId });
        var senderName = namesDict.TryGetValue(userId, out var name) ? name : throw new FriendException("Can not find user by Id.");
        await _notifier.RequestReceivedAsync(targetId, new FriendRequestDto(friendship.Id, userId, senderName, friendship.CreatedAt));
    }

    public async Task AcceptRequestAsync(Guid userId, Guid requestId)
    {
        var request = await _store.GetAsync(requestId);
		if (request == null)
    	{
        	throw new FriendException("Friend request not found.");
    	}

    	if (request.AddresseeId != userId)
    	{
        	throw new FriendException("This friend request was not sent to you.");
    	}

	    if (request.Status != FriendshipStatus.Pending)
	    {
        	throw new FriendException("This friend request has already been answered.");
    	}
   
		request.Status = FriendshipStatus.Accepted;
        request.RespondedAt = DateTime.UtcNow;
        await _store.UpdateAsync(request);
        _logger.LogInformation($"Friend request {requestId} accepted by {userId}");
        var names = await _store.GetUsernamesAsync(new[] { userId });
        var accepterName = names.TryGetValue(userId, out var name) ? name : throw new FriendException("Can not find user by Id.");
        await _notifier.RequestAcceptedAsync(request.RequesterId, new FriendDto(userId, accepterName, _presence.GetStatus(userId)));
    }

    public async Task DeclineRequestAsync(Guid userId, Guid requestId)
    {
        var request = await _store.GetAsync(requestId);
		
		if (request == null)
    	{
        	throw new FriendException("Friend request not found.");
    	}

    	if (request.AddresseeId != userId)
    	{
        	throw new FriendException("This friend request was not sent to you.");
    	}

	    if (request.Status != FriendshipStatus.Pending)
	    {
        	throw new FriendException("This friend request has already been answered.");
    	}
      
        await _store.DeleteAsync(request);
        _logger.LogInformation($"Friend request {requestId} declined by {userId}");
    }

    public async Task RemoveFriendAsync(Guid userId, Guid friendId)
    {
        var link = await _store.FindAnyBetweenAsync(userId, friendId);
        if (link == null || link.Status != FriendshipStatus.Accepted)
        {
            _logger.LogWarning($"User {userId} tried to remove {friendId}, but they are not friends.");
            throw new FriendException("You are not friends with this user.");
        }

        await _store.DeleteAsync(link);
        _logger.LogInformation($"Friend link {link.Id} deleted: {userId} unfriended {friendId}");
        await _notifier.FriendRemovedAsync(friendId, userId);
    }

    public async Task<List<FriendDto>> GetFriendsAsync(Guid userId)
    {
        var links = await _store.GetAcceptedAsync(userId);
        var friendIds = links.Select(f => f.RequesterId == userId ? f.AddresseeId : f.RequesterId).ToList();
        var names = await _store.GetUsernamesAsync(friendIds);

        return friendIds.Where(names.ContainsKey).Select(id => new FriendDto(id, names[id], _presence
                .GetStatus(id))).OrderByDescending(f => f.Status != PresenceStatus.Offline)
                .ThenBy(f => f.Username).ToList();
    }

    public async Task<List<FriendRequestDto>> GetRequestsAsync(Guid userId)
    {
        var incoming = await _store.GetIncomingAsync(userId);
        var names = await _store.GetUsernamesAsync(incoming.Select(r => r.RequesterId));

        return incoming.Where(r => names.ContainsKey(r.RequesterId)).OrderByDescending(r => r.CreatedAt)
            .Select(r => new FriendRequestDto(r.Id, r.RequesterId, names[r.RequesterId], r.CreatedAt)).ToList();
    }
    

    private static RelationState GetRelation(Guid me, Friendship? link)
    {
        if (link == null)
        {
            return RelationState.None;
        }
        else if (link.Status == FriendshipStatus.Accepted)
        {
            return RelationState.Friends;
        }
        else if (link.RequesterId == me)
        {
            return RelationState.RequestSent;
        }
        else
        {
            return RelationState.RequestReceived;
        }
    }
    
    public async Task InviteToLobbyAsync(Guid userId, Guid friendId, string lobbyCode)
    {
        var link = await _store.FindAnyBetweenAsync(userId, friendId);
        if (link == null || link.Status != FriendshipStatus.Accepted)
            throw new FriendException("Вы не друзья с этим игроком.");

        var status = _presence.GetStatus(friendId);
        if (status == PresenceStatus.Offline)
            throw new FriendException("Этот игрок не в сети.");
        if (status == PresenceStatus.InGame)
            throw new FriendException("Этот игрок уже играет.");

        var names = await _store.GetUsernamesAsync(new[] { userId });
        var senderName = names.TryGetValue(userId, out var name) ? name : "Unknown";

        var session = _games.GetSession(lobbyCode) ?? throw new FriendException("Комната не найдена.");
        lock (session.Gate)
        {
            var state = session.GetGameState();
            if (state.Status != GameStatus.WaitingForPlayers)
                throw new FriendException("Игра уже началась.");
            if (state.GetPlayer(userId) is null)
                throw new FriendException("Вы не в этой комнате.");
        }

        await _notifier.LobbyInviteAsync(friendId, new LobbyInviteDto(userId, senderName, lobbyCode));
    }
}
