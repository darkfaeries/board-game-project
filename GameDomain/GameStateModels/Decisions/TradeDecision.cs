public class TradeDecision : PendingDecision
{
    public static bool HasValidResources(IReadOnlyDictionary<ResourceType, int>? offered,
        IReadOnlyDictionary<ResourceType, int>? requested) =>
        offered != null && requested != null && (offered.Count > 0 || requested.Count > 0) &&
        offered.All(item => Enum.IsDefined(item.Key) && item.Value > 0) &&
        requested.All(item => Enum.IsDefined(item.Key) && item.Value > 0);

    public Guid TradeId { get; set; } = Guid.NewGuid();
    public Guid SourcePlayerId { get; set; }
    public Guid TargetPlayerId { get; set; }
    public Dictionary<ResourceType, int> OfferedResources { get; set; } = new();
    public Dictionary<ResourceType, int> RequestedResources { get; set; } = new();
}