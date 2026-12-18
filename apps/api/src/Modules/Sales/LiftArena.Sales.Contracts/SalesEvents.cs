using LiftArena.SharedKernel.Domain;

namespace LiftArena.Sales.Contracts;

/// <summary>A product's stock at a location fell to its low-stock threshold (#50): the gym's managers hear about it once per drop.</summary>
[EventName("sales.low_stock")]
public sealed record LowStockReached(Guid GymId, Guid LocationId, Guid ProductId, string ProductName, int Quantity, DateTimeOffset OccurredAt) : IDomainEvent;
