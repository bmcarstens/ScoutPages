namespace ScoutPages.Core.Entities;

/// <summary>Marker for rows that are never physically deleted.</summary>
public interface ISoftDelete
{
    bool IsDeleted { get; set; }
    DateTime? DeletedAt { get; set; }
}

public abstract class BaseEntity : ISoftDelete, IOrgScoped
{
    public int Id { get; set; }
    /// <summary>The unit the row belongs to (see Organization).</summary>
    public int OrganizationId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAt { get; set; }
}
