using DealDrop.Domain.Deals;
using DealDrop.Domain.Reservations;

namespace DealDrop.Application.Authorization;

public sealed record DealResource(Guid CreatedByUserId, DealStatus Status);
public sealed record DealRelatedResource(Guid DealCreatedByUserId);
public sealed record CustomerResource(Guid CustomerId);
public sealed record ReservationResource(Guid CustomerId, ReservationStatus Status);
