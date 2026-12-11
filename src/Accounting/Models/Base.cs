using Accounting.Interfaces;

namespace Accounting.Models;

/// <summary>Base of every table: a surrogate key and audit timestamps (UTC, second precision).</summary>
public abstract class AccountingModel
{
    public long Id { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>A record that can be soft deleted (<see cref="DeletedAt"/>) and recycled.</summary>
public abstract class SoftDeletableModel : AccountingModel
{
    public DateTime? DeletedAt { get; set; }
    public DateTime? DestroyedAt { get; set; }
}

/// <summary>A record that belongs to one entity.</summary>
public abstract class SegregatedModel : SoftDeletableModel, ISegregatable
{
    public long EntityId { get; set; }
    public Entity? Entity { get; set; }
}
