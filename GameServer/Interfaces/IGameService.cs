namespace GameServer;

public interface IGameService
{
    bool StartGame(GameSession session);
    SetupDiceResult RollSetupDice(GameSession session, Guid playerId);
    bool SubmitInitialPlacement(GameSession session, Guid playerId, AxialCoords nodeCoords);
    void OnSevenRolled(GameSession session);
    Guid TradeWithPlayer(
        GameSession session,
        Guid sourcePlayerId,
        Guid targetPlayerId,
        Dictionary<ResourceType, int> offeredResources,
        Dictionary<ResourceType, int> requestedResources);
    bool SubmitDiscardResources(
        GameSession session,
        Guid playerId,
        Dictionary<ResourceType, int> selectedResources);
    void ConvertExplorerToCamp(GameSession session, Guid playerId, AxialCoords nodeCoords);
    void CreateExplorer(GameSession session, Guid playerId, AxialCoords nodeCoords);
    List<AxialCoords> MoveExplorer(GameSession session, Guid playerId, List<AxialCoords> route);
    bool SubmitChooseEnemy(GameSession session, Guid playerId, Guid decisionId, EnemyType enemyType);
    (bool isSuccess, List<AxialCoords>? moveResult) SubmitChooseEnemyDestination(
        GameSession session,
        Guid playerId,
        Guid decisionId,
        AxialCoords? destination
    );
    (bool isSuccess, List<AxialCoords>? moveResult) SubmitChooseStealTarget(
        GameSession session,
        Guid playerId,
        Guid decisionId,
        Guid? targetPlayerId
    );
    (bool isSuccess, List<AxialCoords>? moveResult) SubmitChooseDesertificationHex(
        GameSession session,
        Guid playerId,
        Guid decisionId,
        AxialCoords? hexCoords
    );
    bool SubmitTradeDecision(
        GameSession session,
        Guid tradeId, 
        bool isAccepted);
}