using Microsoft.EntityFrameworkCore;
using ScoutPages.Core.Entities;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Services;

/// <summary>Whether a list item is offered on a question, and (events) its cost there; a null cost is the list's.</summary>
public record ListChoice(int ItemId, bool Included, decimal? Cost = null);

/// <summary>
/// Event and post questions whose options come from a managed list (Lists tab). Each question offers the items checked
/// for it: an unchecked item's option is kept soft-deleted and marked Excluded, so it stays off when the list changes and
/// gets its answers back when it's checked again. On events an item's cost can be set per event (CustomCost); otherwise
/// it follows the list.
/// </summary>
public static class ListOptions
{
    /// <summary>
    /// Makes a question's options match its list: one option per checked item, in list order (item name and cost).
    /// With choices (the editor's checkboxes and costs) those are applied; without, the question keeps its choices.
    /// Options for items still in the list are kept, so answers already given stay attached; the rest are hidden.
    /// Load the question's excluded options first (LoadExcludedAsync).
    /// </summary>
    public static void Apply(EventQuestion q, IReadOnlyList<ItemListItem> items, IReadOnlyList<ListChoice>? choices = null) =>
        Apply(q.Options, items, choices, () => new EventQuestionOption(), (o, item, choice) =>
        {
            if (choice?.Cost is decimal cost)
            {
                o.AdditionalCost = Math.Max(0, Math.Round(cost, 2));
                o.CustomCost = o.AdditionalCost != (item.Cost ?? 0);
            }
            else if (!o.CustomCost) o.AdditionalCost = item.Cost ?? 0;
        });

    /// <summary>The same for a post question (posts have no costs).</summary>
    public static void Apply(PostQuestion q, IReadOnlyList<ItemListItem> items, IReadOnlyList<ListChoice>? choices = null) =>
        Apply(q.Options, items, choices, () => new PostQuestionOption());

    private static void Apply<TOption>(ICollection<TOption> options, IReadOnlyList<ItemListItem> items, IReadOnlyList<ListChoice>? choices,
        Func<TOption> create, Action<TOption, ItemListItem, ListChoice?>? extra = null) where TOption : IListOption
    {
        var now = DateTime.UtcNow;
        var byItem = choices?.GroupBy(c => c.ItemId).ToDictionary(g => g.Key, g => g.Last());
        // A question offering only some of its list gets items added to the list later unchecked; one offering all, checked.
        var someOff = options.Any(o => o.IsDeleted && o.Excluded && items.Any(i => i.Id == o.ListItemId));
        foreach (var o in options.Where(o => !o.IsDeleted && (o.ListItemId == null || items.All(i => i.Id != o.ListItemId))).ToList())
        {
            o.IsDeleted = true; o.DeletedAt = now;
        }
        for (var j = 0; j < items.Count; j++)
        {
            var item = items[j];
            var o = options.Where(x => x.ListItemId == item.Id && (!x.IsDeleted || x.Excluded)).OrderBy(x => x.IsDeleted).FirstOrDefault();
            ListChoice? choice = null;
            var include = byItem != null ? byItem.TryGetValue(item.Id, out choice) && choice.Included
                : o != null ? !o.IsDeleted : !someOff;
            if (o == null) { o = create(); o.ListItemId = item.Id; options.Add(o); }
            o.Text = item.Name; o.SortOrder = j;
            if (include) { o.IsDeleted = false; o.DeletedAt = null; o.Excluded = false; }
            else
            {
                if (!o.IsDeleted) { o.IsDeleted = true; o.DeletedAt = now; }
                o.Excluded = true;
            }
            extra?.Invoke(o, item, choice);
        }
    }

    public static Task<List<ItemListItem>> ItemsAsync(AppDbContext db, int listId) =>
        db.ItemListItems.Where(i => i.ListId == listId).OrderBy(i => i.SortOrder).ThenBy(i => i.Id).ToListAsync();

    /// <summary>
    /// Loads the unchecked (excluded) options of these questions, which the soft-delete filter leaves out of
    /// Include(q => q.Options); once tracked, they're in their questions' Options too.
    /// </summary>
    public static Task LoadExcludedAsync(AppDbContext db, IReadOnlyCollection<EventQuestion> questions)
    {
        var ids = questions.Where(q => q.Id != 0).Select(q => q.Id).ToList();
        return db.EventQuestionOptions.IgnoreQueryFilters(QueryFilters.AllButTenant).Where(o => ids.Contains(o.QuestionId) && o.IsDeleted && o.Excluded).LoadAsync();
    }

    public static Task LoadExcludedAsync(AppDbContext db, IReadOnlyCollection<PostQuestion> questions)
    {
        var ids = questions.Where(q => q.Id != 0).Select(q => q.Id).ToList();
        return db.PostQuestionOptions.IgnoreQueryFilters(QueryFilters.AllButTenant).Where(o => ids.Contains(o.QuestionId) && o.IsDeleted && o.Excluded).LoadAsync();
    }

    /// <summary>After a list's items change: updates the questions that use it on posts and on events that haven't ended.</summary>
    public static async Task RefreshQuestionsAsync(AppDbContext db, int listId)
    {
        var now = DateTime.UtcNow;
        var questions = await db.EventQuestions.Include(q => q.Options)
            .Where(q => q.ListId == listId && q.Event.EndDateTime >= now).ToListAsync();
        var postQuestions = await db.PostQuestions.Include(q => q.Options).Where(q => q.ListId == listId).ToListAsync();
        if (questions.Count == 0 && postQuestions.Count == 0) return;
        await LoadExcludedAsync(db, questions);
        await LoadExcludedAsync(db, postQuestions);
        var items = await ItemsAsync(db, listId);
        foreach (var q in questions) Apply(q, items);
        foreach (var q in postQuestions) Apply(q, items);
        await db.SaveChangesAsync();
    }
}
