using Microsoft.EntityFrameworkCore;
using ScoutPages.Core.Entities;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Services;

/// <summary>Event and post questions whose options come from a managed list (Lists tab).</summary>
public static class ListOptions
{
    /// <summary>
    /// Makes a question's options match its list: one option per item, in list order (item name and cost). Options
    /// for items still in the list are kept, so answers already given stay attached; the rest are hidden.
    /// </summary>
    public static void Apply(EventQuestion q, IReadOnlyList<ItemListItem> items) =>
        Apply(q.Options, items, () => new EventQuestionOption(), (o, item) => o.AdditionalCost = item.Cost ?? 0);

    /// <summary>The same for a post question (posts have no costs).</summary>
    public static void Apply(PostQuestion q, IReadOnlyList<ItemListItem> items) => Apply(q.Options, items, () => new PostQuestionOption());

    private static void Apply<TOption>(ICollection<TOption> options, IReadOnlyList<ItemListItem> items, Func<TOption> create,
        Action<TOption, ItemListItem>? extra = null) where TOption : IListOption
    {
        var now = DateTime.UtcNow;
        foreach (var o in options.Where(o => !o.IsDeleted && (o.ListItemId == null || items.All(i => i.Id != o.ListItemId))).ToList())
        {
            o.IsDeleted = true; o.DeletedAt = now;
        }
        for (var j = 0; j < items.Count; j++)
        {
            var item = items[j];
            var o = options.FirstOrDefault(x => !x.IsDeleted && x.ListItemId == item.Id);
            if (o == null) { o = create(); o.ListItemId = item.Id; options.Add(o); }
            o.Text = item.Name; o.SortOrder = j;
            extra?.Invoke(o, item);
        }
    }

    public static Task<List<ItemListItem>> ItemsAsync(AppDbContext db, int listId) =>
        db.ItemListItems.Where(i => i.ListId == listId).OrderBy(i => i.SortOrder).ThenBy(i => i.Id).ToListAsync();

    /// <summary>After a list's items change: updates the questions that use it on posts and on events that haven't ended.</summary>
    public static async Task RefreshQuestionsAsync(AppDbContext db, int listId)
    {
        var now = DateTime.UtcNow;
        var questions = await db.EventQuestions.Include(q => q.Options)
            .Where(q => q.ListId == listId && q.Event.EndDateTime >= now).ToListAsync();
        var postQuestions = await db.PostQuestions.Include(q => q.Options).Where(q => q.ListId == listId).ToListAsync();
        if (questions.Count == 0 && postQuestions.Count == 0) return;
        var items = await ItemsAsync(db, listId);
        foreach (var q in questions) Apply(q, items);
        foreach (var q in postQuestions) Apply(q, items);
        await db.SaveChangesAsync();
    }
}
