using System;

public sealed record ProductionPosition(int Q, int R);
public sealed record ResourceProductionGrant(
    ProductionPosition Hex, ProductionPosition Camp, Guid PlayerId, ResourceType Resource, int Amount);
public sealed record ResourceProduction(
    Guid EventId, ProductionPosition[] Hexes, ResourceProductionGrant[] Grants);
