namespace GameServer;

public sealed record SetupDiceResult(
    Guid PlayerId,
    int DiceRoll,
    bool OrderFinalized,
    Guid[] PlayersToRollNext,
    Guid[] SetupPlayerOrder);
