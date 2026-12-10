namespace ScoutPages.Core.Entities;

/// <summary>A named list of items (a price list, a gear list…) on the Lists tab. Content Writers manage lists.</summary>
public class ItemList : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public int CreatedByUserId { get; set; }
    public ICollection<ItemListItem> Items { get; set; } = new List<ItemListItem>();
}

/// <summary>One item in a list, usually loaded from a CSV. Its icon is kept like other icons (Icons table, kind "listitems").</summary>
public class ItemListItem : BaseEntity, IHasIcon
{
    public int ListId { get; set; }
    public ItemList List { get; set; } = null!;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public decimal? Cost { get; set; }
    public int SortOrder { get; set; }
    /// <summary>Changes on every upload, so icon URLs can be cached forever.</summary>
    public string? IconVersion { get; set; }
}

/// <summary>A question option that can be made from a list item (event and post questions).</summary>
public interface IListOption
{
    string Text { get; set; }
    int SortOrder { get; set; }
    int? ListItemId { get; set; }
    /// <summary>
    /// Its list item was unchecked on this question: kept (soft-deleted) so the item stays off when the list changes,
    /// and brought back with its answers when it's checked again.
    /// </summary>
    bool Excluded { get; set; }
    bool IsDeleted { get; set; }
    DateTime? DeletedAt { get; set; }
}
