using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ScoutPages.Api.Services;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Enums;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Controllers;

[Authorize, Route("api/posts")]
public partial class PostsController(AppDbContext db, AccessService access, Announcements announce, Audit audit) : ApiControllerBase
{
    private IQueryable<Post> Visible()
    {
        var q = db.Posts.AsNoTracking();
        if (Me.Has(SystemRoles.ContentWriter)) return q;
        var t = Me.Type; var me = Me.Id; var now = DateTime.UtcNow;
        // Unpublished posts, and published ones outside their show-on / hide-after dates, are only for Content Writers (above)
        // and the members they let edit them.
        return q.Where(p => (p.IsPublished && (p.ShowOn == null || p.ShowOn <= now) && (p.HideAfter == null || p.HideAfter > now)
                            && (p.IsPublic || p.AuthorUserId == me || p.Audience == UserType.None || (p.Audience & t) != 0))
                            || p.Editors.Any(e => e.UserId == me));
    }

    /// <summary>Posts the signed-in member can see, newest first. Pages are left out, except for Content Writers (who edit them).</summary>
    [HttpGet]
    public async Task<IActionResult> List()
    {
        var me = Me.Id; var t = Me.Type; var writer = Me.Has(SystemRoles.ContentWriter); var now = DateTime.UtcNow;
        var posts = await Visible().Where(p => !p.IsPage || writer || p.Editors.Any(e => e.UserId == me)).OrderByDescending(p => p.CreatedAt).Take(200).Select(p => new
        {
            p.Id, p.Title, p.Description, p.Audience, p.IsPublic, p.ReadRsvpRequired, p.CreatedAt, p.FocusDocumentId, p.IsPublished, author = p.Author.DisplayName,
            p.IsPage, p.PageSlug, p.ShowOn, p.HideAfter,
            // Content Writers, and members they let edit this post.
            canEdit = writer || p.Editors.Any(e => e.UserId == me),
            // Published and within its dates (Content Writers also see the rest, marked).
            isVisible = p.IsPublished && (p.ShowOn == null || p.ShowOn <= now) && (p.HideAfter == null || p.HideAfter > now),
            read = p.Rsvps.Any(r => r.UserId == me),
            // Questions asked of your member type (answering them confirms reading).
            hasQuestions = p.Questions.Any(q => q.ForUserTypes == UserType.None || (q.ForUserTypes & t) != 0),
            documents = p.Documents.Select(d => new { d.Document.Id, d.Document.Title, d.Document.FileName, d.Document.ContentType })
        }).ToListAsync();
        return Ok(posts);
    }

    /// <summary>
    /// A post with its attachments, whether you've confirmed reading it, and its questions with your current answers
    /// (answering the questions confirms reading).
    /// </summary>
    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id)
    {
        var me = Me.Id; var now = DateTime.UtcNow;
        var p = await Visible().Where(p => p.Id == id).Select(p => new
        {
            p.Id, p.Title, p.Description, p.Audience, p.IsPublic, p.ReadRsvpRequired, p.CreatedAt, p.AuthorUserId, p.FocusDocumentId, p.IsPublished, p.PublishedAt,
            p.IsPage, p.PageSlug, p.ShowOn, p.HideAfter,
            isVisible = p.IsPublished && (p.ShowOn == null || p.ShowOn <= now) && (p.HideAfter == null || p.HideAfter > now),
            author = p.Author.DisplayName, read = p.Rsvps.Any(r => r.UserId == me),
            readAt = p.Rsvps.Where(r => r.UserId == me).Select(r => (DateTime?)r.RsvpAt).FirstOrDefault(),
            documents = p.Documents.Select(d => new { d.Document.Id, d.Document.Title, d.Document.FileName, d.Document.DocumentType, d.Document.ContentType })
        }).FirstOrDefaultAsync();
        if (p == null) return NotFound();
        var writer = Me.Has(SystemRoles.ContentWriter);
        var canEdit = writer || await access.IsPostEditorAsync(id);
        var questions = await LoadQuestionsAsync(id);
        var itemIds = questions.SelectMany(q => q.Options).Where(o => o.ListItemId != null).Select(o => o.ListItemId!.Value).Distinct().ToList();
        var icons = (await db.ItemListItems.AsNoTracking().Where(i => itemIds.Contains(i.Id) && i.IconVersion != null).Select(i => new { i.Id, i.IconVersion }).ToListAsync())
            .ToDictionary(i => i.Id, i => ImageSniffer.IconUrl(ListImport.IconKind, i.Id, i.IconVersion));
        var mine = await db.PostResponses.AsNoTracking().Include(r => r.Answers)
            .Where(r => r.PostId == id && r.UserId == me && r.IsCurrent).FirstOrDefaultAsync();
        return Ok(new
        {
            p.Id, p.Title, p.Description, p.Audience, p.IsPublic, p.ReadRsvpRequired, p.CreatedAt, p.AuthorUserId, p.FocusDocumentId, p.IsPublished,
            p.PublishedAt, p.IsPage, p.PageSlug, p.ShowOn, p.HideAfter, p.isVisible, p.author, p.read, p.readAt, p.documents,
            // canEdit: Content Writers and the post's editors. canManage (publish, delete, answers, editors): Content Writers.
            canEdit, canManage = writer,
            questions = questions.Select(q => new
            {
                q.Id, q.Text, q.Type, q.IsRequired, q.SortOrder, q.ChoiceCount, q.ListId, q.ForUserTypes,
                forMe = Questions.AppliesTo(q.ForUserTypes, Me.Type),
                options = q.Options.OrderBy(o => o.SortOrder).Select(o => new
                {
                    o.Id, o.Text, o.SortOrder, o.ListItemId, iconUrl = o.ListItemId is int li && icons.TryGetValue(li, out var url) ? url : null
                }),
            }),
            respondedAt = mine?.CreatedAt,
            myAnswers = mine == null ? [] : mine.Answers.GroupBy(a => a.QuestionId).Select(g => new Questions.AnswerDto(g.Key,
                g.Select(a => a.BoolValue).FirstOrDefault(b => b != null), g.Where(a => a.OptionId != null).OrderBy(a => a.Rank ?? 0).Select(a => a.OptionId!.Value).ToList())).ToList(),
        });
    }

    private Task<List<PostQuestion>> LoadQuestionsAsync(int postId) =>
        db.PostQuestions.AsNoTracking().Include(q => q.Options).Where(q => q.PostId == postId).OrderBy(q => q.SortOrder).ToListAsync();

    private static List<Questions.Shape> Shapes(IEnumerable<PostQuestion> questions) => questions
        .Select(q => new Questions.Shape(q.Id, q.Text, q.Type, q.IsRequired, q.ChoiceCount, q.Options.Select(o => o.Id).ToList())).ToList();

    public record AnswersRequest(List<Questions.AnswerDto>? Answers);

    /// <summary>
    /// Saves your answers to the post's questions (required ones must be answered) and marks the post read for you.
    /// Answering again replaces your answers; earlier ones are kept.
    /// </summary>
    [HttpPost("{id:int}/responses")]
    public async Task<IActionResult> Respond(int id, [FromBody] AnswersRequest req)
    {
        var post = await db.Posts.FindAsync(id);
        if (post == null || !access.CanViewPost(post) || !AccessService.IsShown(post, DateTime.UtcNow)) return NotFound();
        // Only the questions asked of your member type.
        var questions = (await LoadQuestionsAsync(id)).Where(q => Questions.AppliesTo(q.ForUserTypes, Me.Type)).ToList();
        if (questions.Count == 0) return Problem400("This post has no questions for you.");
        var answers = req.Answers ?? [];
        var shapes = Shapes(questions);
        var errors = Questions.Validate(shapes, answers, enforceRequired: true);
        if (errors.Count > 0) return Problem400(errors.ToArray());
        await db.PostResponses.Where(r => r.PostId == id && r.UserId == Me.Id && r.IsCurrent)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.IsCurrent, false));
        var response = new PostResponse { PostId = id, UserId = Me.Id };
        foreach (var a in Questions.Flatten(shapes, answers))
            response.Answers.Add(new PostAnswer { QuestionId = a.QuestionId, BoolValue = a.BoolValue, OptionId = a.OptionId, Rank = a.Rank });
        db.PostResponses.Add(response);
        if (!await db.PostRsvps.AnyAsync(r => r.PostId == id && r.UserId == Me.Id)) db.PostRsvps.Add(new PostRsvp { PostId = id, UserId = Me.Id });
        await db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>
    /// Content Writer: everyone's current answers, one row per member with one column per question, plus who in the
    /// audience hasn't answered. With format=csv, a spreadsheet of the answers.
    /// </summary>
    [HttpGet("{id:int}/responses")]
    public async Task<IActionResult> Responses(int id, [FromQuery] string? format)
    {
        if (!Me.Has(SystemRoles.ContentWriter)) return Forbidden();
        var post = await db.Posts.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id);
        if (post == null) return NotFound();
        var questions = await LoadQuestionsAsync(id);
        // Options removed since someone answered keep their text.
        var qIds = questions.Select(q => q.Id).ToList();
        var optionText = await db.PostQuestionOptions.IgnoreQueryFilters(QueryFilters.AllButTenant).AsNoTracking().Where(o => qIds.Contains(o.QuestionId))
            .ToDictionaryAsync(o => o.Id, o => o.Text);
        var responses = await db.PostResponses.AsNoTracking().Include(r => r.Answers).Where(r => r.PostId == id && r.IsCurrent)
            .OrderBy(r => r.User.DisplayName).Select(r => new { r.UserId, r.User.DisplayName, r.User.Email, r.User.UserType, r.CreatedAt, r.Answers }).ToListAsync();
        // Youth Protection: a youth member's email is shown only to User Managers and Youth Protection Officers, never in the CSV.
        var seesYouth = YouthPrivacy.SeesYouthContact(Me) && format != "csv";
        var rows = responses.Select(r => new
        {
            r.UserId, r.DisplayName, Email = r.UserType == UserType.Scout && !seesYouth ? null : r.Email, submittedAt = r.CreatedAt,
            answers = questions.Select(q => Questions.Describe(q.Type,
                r.Answers.Where(a => a.QuestionId == q.Id).Select(a => (a.BoolValue, a.OptionId, a.Rank)),
                o => optionText.TryGetValue(o, out var t) ? t : null)).ToList(),
        }).ToList();
        await audit.LogAsync("PostResponsesViewed", "Post", id, format);
        if (format == "csv")
        {
            var sb = new StringBuilder(string.Join(",", new[] { "Name", "Email", "Answered" }.Concat(questions.Select(q => q.Text)).Select(Questions.Csv)) + "\n");
            foreach (var r in rows)
                sb.Append(string.Join(",", new[] { r.DisplayName, r.Email, r.submittedAt.ToString("yyyy-MM-dd HH:mm") + " UTC" }.Concat(r.answers).Select(Questions.Csv)) + "\n");
            return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray(), "text/csv", $"post-{id}-responses.csv");
        }
        var answered = rows.Select(r => r.UserId).ToHashSet();
        var notAnswered = await db.Users.AsNoTracking()
            .Where(u => u.IsActive && !u.IsDeleted && u.ApprovedAt != null).OfTypes(post.Audience)
            .OrderBy(u => u.DisplayName).Select(u => new { u.Id, u.DisplayName }).ToListAsync();
        return Ok(new
        {
            post.Id, post.Title,
            questions = questions.Select(q => new { q.Id, q.Text, q.Type, q.ForUserTypes }),
            rows,
            notAnswered = notAnswered.Where(u => !answered.Contains(u.Id)),
        });
    }

    public record PostOptionDto(int? Id, string Text);
    /// <summary>
    /// ListId: take the options from a managed list (Lists tab); Options is then ignored. ListItems: which of the list's
    /// items are offered (costs are ignored); null keeps the question's current choices (a new question offers every item).
    /// </summary>
    public record PostQuestionDto(int? Id, string Text, QuestionType Type, bool IsRequired, int ChoiceCount, List<PostOptionDto>? Options, int? ListId = null,
        UserType ForUserTypes = UserType.None, List<ListChoice>? ListItems = null);
    /// <summary>Questions: null leaves them as they are; an empty list removes them (answers already given are kept).</summary>
    public record PostRequest(string Title, string Description, UserType Audience, bool IsPublic, bool ReadRsvpRequired, List<int>? DocumentIds, bool Notify,
        int? FocusDocumentId = null, bool IsPublished = true, List<PostQuestionDto>? Questions = null, bool IsPage = false, string? PageSlug = null,
        DateTime? ShowOn = null, DateTime? HideAfter = null);

    /// <summary>Show-on and hide-after as stored (UTC), or why they can't be used.</summary>
    private static (DateTime? ShowOn, DateTime? HideAfter, string? Error) Dates(PostRequest req)
    {
        var show = req.ShowOn is { } s ? DateTime.SpecifyKind(s.ToUniversalTime(), DateTimeKind.Utc) : (DateTime?)null;
        var hide = req.HideAfter is { } h ? DateTime.SpecifyKind(h.ToUniversalTime(), DateTimeKind.Utc) : (DateTime?)null;
        return show != null && hide != null && hide <= show ? (null, null, "Hide after must be later than show on.") : (show, hide, null);
    }

    [System.Text.RegularExpressions.GeneratedRegex("^[a-z0-9](?:[a-z0-9-]{0,78}[a-z0-9])?$")]
    private static partial System.Text.RegularExpressions.Regex PageSlugShape();

    /// <summary>A page's slug as stored (null: home page content, or not a page), or the reason it can't be used.</summary>
    private async Task<(string? Slug, string? Error)> PageSlugAsync(PostRequest req, int? postId)
    {
        if (!req.IsPage || string.IsNullOrWhiteSpace(req.PageSlug)) return (null, null);
        var slug = req.PageSlug.Trim().ToLowerInvariant();
        if (!PageSlugShape().IsMatch(slug)) return (null, "A page address uses lowercase letters, digits and hyphens (up to 80, not starting or ending with a hyphen).");
        if (await db.Posts.AnyAsync(p => p.IsPage && p.PageSlug == slug && p.Id != postId)) return (null, $"Another page already uses /pages/{slug}.");
        return (slug, null);
    }

    /// <summary>Content Writer: creates a post (Markdown) with attachments and an optional focus image. Attachments on a public post become public.</summary>
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] PostRequest req)
    {
        if (!Me.Has(SystemRoles.ContentWriter)) return Forbidden();
        if (string.IsNullOrWhiteSpace(req.Title)) return Problem400("Title is required.");
        if (await AttachmentProblemAsync(req.DocumentIds, null) is { } attachError) return Problem400(attachError);
        if (await FocusImage.ValidateAsync(db, req.FocusDocumentId, req.DocumentIds) is { } focusError) return Problem400(focusError);
        var (pageSlug, slugError) = await PageSlugAsync(req, null);
        if (slugError != null) return Problem400(slugError);
        var (showOn, hideAfter, dateError) = Dates(req);
        if (dateError != null) return Problem400(dateError);
        var post = new Post
        {
            Title = req.Title.Trim(), Description = req.Description ?? "", Audience = req.Audience,
            IsPublic = req.IsPublic, ReadRsvpRequired = req.ReadRsvpRequired, AuthorUserId = Me.Id, FocusDocumentId = req.FocusDocumentId,
            IsPublished = req.IsPublished, PublishedAt = req.IsPublished ? DateTime.UtcNow : null,
            IsPage = req.IsPage, PageSlug = pageSlug, ShowOn = showOn, HideAfter = hideAfter,
        };
        if (ValidateQuestions(req.Questions) is { } qError) return Problem400(qError);
        db.Posts.Add(post);
        await db.SaveChangesAsync();
        await SetDocuments(post.Id, req.DocumentIds, post.IsPublic);
        if (req.Questions != null) await SetQuestionsAsync(post.Id, req.Questions);
        // The audience's email goes out when the post is first published (now, or later from a draft), or on its show-on date.
        if (post.IsPublished) { await announce.PostPublishedAsync(post, req.Notify); await db.SaveChangesAsync(); }
        return Ok(new { post.Id });
    }

    /// <summary>
    /// Content Writer, or a member they let edit this post: updates it. An editor changes its text, audience, questions
    /// and attachments; publishing, where it shows (public, page, show-on and hide-after) and emails stay with Content
    /// Writers, and new attachments must be the editor's own uploads.
    /// </summary>
    [HttpPut("{id:int}")]
    public async Task<IActionResult> Update(int id, [FromBody] PostRequest req)
    {
        var writer = Me.Has(SystemRoles.ContentWriter);
        if (!writer && !await access.CanEditPostAsync(id)) return Forbidden();
        var post = await db.Posts.FirstOrDefaultAsync(p => p.Id == id);
        if (post == null) return NotFound();
        if (!writer)
        {
            req = req with
            {
                IsPublished = post.IsPublished, IsPublic = post.IsPublic, IsPage = post.IsPage, PageSlug = post.PageSlug,
                ShowOn = post.ShowOn, HideAfter = post.HideAfter, Notify = false,
            };
            // A youth editor changes the text, questions and attachments only: who it's for and what it requires stay.
            if (Me.User?.UserType == UserType.Scout)
            {
                var forTypes = await db.PostQuestions.Where(q => q.PostId == id).ToDictionaryAsync(q => q.Id, q => q.ForUserTypes);
                req = req with
                {
                    Audience = post.Audience, ReadRsvpRequired = post.ReadRsvpRequired,
                    Questions = req.Questions?.Select(q => q with { ForUserTypes = q.Id is int qid && forTypes.TryGetValue(qid, out var t) ? t : UserType.None }).ToList(),
                };
            }
            var attached = await db.PostDocuments.Where(d => d.PostId == id).Select(d => d.DocumentId).ToListAsync();
            if (await NotOwnUploadsAsync((req.DocumentIds ?? []).Except(attached).ToList())) return Problem400("Attach documents you uploaded yourself.");
            await audit.LogAsync("PostEditedByEditor", "Post", id);
        }
        if (await AttachmentProblemAsync(req.DocumentIds, id) is { } attachError) return Problem400(attachError);
        if (await FocusImage.ValidateAsync(db, req.FocusDocumentId, req.DocumentIds) is { } focusError) return Problem400(focusError);
        if (ValidateQuestions(req.Questions) is { } qError) return Problem400(qError);
        var (pageSlug, slugError) = await PageSlugAsync(req, id);
        if (slugError != null) return Problem400(slugError);
        var (showOn, hideAfter, dateError) = Dates(req);
        if (dateError != null) return Problem400(dateError);
        post.IsPage = req.IsPage; post.PageSlug = pageSlug; post.ShowOn = showOn; post.HideAfter = hideAfter;
        post.Title = req.Title.Trim(); post.Description = req.Description ?? ""; post.Audience = req.Audience;
        post.IsPublic = req.IsPublic; post.ReadRsvpRequired = req.ReadRsvpRequired; post.FocusDocumentId = req.FocusDocumentId;
        var firstPublish = req.IsPublished && post.PublishedAt == null;
        post.IsPublished = req.IsPublished;
        if (firstPublish) post.PublishedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await SetDocuments(id, req.DocumentIds, post.IsPublic);
        if (req.Questions != null) await SetQuestionsAsync(id, req.Questions);
        if (firstPublish) { await announce.PostPublishedAsync(post, req.Notify); await db.SaveChangesAsync(); }
        return NoContent();
    }

    /// <summary>The most documents a post can have attached.</summary>
    private const int MaxAttachments = 50;

    /// <summary>
    /// Why the documents can't be attached, or null when they can. Every newly attached document must exist, not be a
    /// health form, and be one the member can open themselves: attaching shows it to everyone who sees the post (and, on
    /// a public post, makes it public), so it must not become a way to read or publish someone else's private file (a
    /// channel or RSVP attachment, a privately shared document).
    /// </summary>
    private async Task<string?> AttachmentProblemAsync(List<int>? ids, int? postId)
    {
        var wanted = (ids ?? []).Distinct().ToList();
        if (wanted.Count > MaxAttachments) return $"Attach at most {MaxAttachments} documents.";
        var attached = postId is int pid ? await db.PostDocuments.Where(d => d.PostId == pid).Select(d => d.DocumentId).ToListAsync() : new List<int>();
        foreach (var did in wanted.Except(attached))
        {
            var doc = await db.Documents.FindAsync(did);
            if (doc == null || !await access.CanAttachAsync(doc)) return "Attachment not found.";
        }
        return null;
    }

    /// <summary>
    /// Sets the post's attachments. On a public post they are made public too, so visitors who aren't signed in can
    /// open them (only Content Writers save posts, and they may publish documents).
    /// </summary>
    private async Task SetDocuments(int postId, List<int>? ids, bool isPublic)
    {
        ids ??= [];
        var current = await db.PostDocuments.Where(d => d.PostId == postId).ToListAsync();
        foreach (var d in current.Where(d => !ids.Contains(d.DocumentId))) db.PostDocuments.Remove(d);
        foreach (var did in ids.Distinct().Where(i => current.All(c => c.DocumentId != i)))
        {
            var doc = await db.Documents.FindAsync(did);
            if (doc != null && !doc.IsHealth) db.PostDocuments.Add(new PostDocument { PostId = postId, DocumentId = did });
        }
        if (isPublic)
            foreach (var doc in await db.Documents.Where(d => ids.Contains(d.Id) && (d.DocumentType & DocumentType.Health) == 0 && !d.IsPublic).ToListAsync())
            {
                doc.IsPublic = true;
                doc.Visibility |= DocumentVisibility.Public;
            }
        await db.SaveChangesAsync();
    }

    private static string? ValidateQuestions(List<PostQuestionDto>? questions)
    {
        foreach (var q in questions ?? [])
        {
            if (string.IsNullOrWhiteSpace(q.Text)) return "Every question needs its text.";
            if (q.Type != QuestionType.Boolean && q.ListId == null && (q.Options ?? []).All(o => string.IsNullOrWhiteSpace(o.Text)))
                return $"\"{q.Text.Trim()}\" needs options, or a list to take them from.";
        }
        return null;
    }

    /// <summary>Saves the post's questions and options (removed ones are hidden; answers already given are kept).</summary>
    private async Task SetQuestionsAsync(int postId, List<PostQuestionDto> reqQs)
    {
        var questions = await db.PostQuestions.Include(q => q.Options).Where(q => q.PostId == postId).ToListAsync();
        var now = DateTime.UtcNow;
        foreach (var q in questions.Where(q => reqQs.All(r => r.Id != q.Id)))
        {
            q.IsDeleted = true; q.DeletedAt = now;
            foreach (var o in q.Options) { o.IsDeleted = true; o.DeletedAt = now; }
        }
        var listItems = new Dictionary<int, List<ItemListItem>>();
        foreach (var lid in reqQs.Where(q => q.Type != QuestionType.Boolean && q.ListId != null).Select(q => q.ListId!.Value).Distinct())
            if (await db.ItemLists.AnyAsync(l => l.Id == lid)) listItems[lid] = await ListOptions.ItemsAsync(db, lid);
        await ListOptions.LoadExcludedAsync(db, questions);
        for (var i = 0; i < reqQs.Count; i++)
        {
            var rq = reqQs[i];
            var q = rq.Id == null ? null : questions.FirstOrDefault(x => x.Id == rq.Id);
            if (q == null) { q = new PostQuestion { PostId = postId }; db.PostQuestions.Add(q); }
            q.Text = rq.Text.Trim(); q.Type = rq.Type; q.IsRequired = rq.IsRequired; q.ChoiceCount = Math.Max(0, rq.ChoiceCount); q.SortOrder = i;
            q.ForUserTypes = rq.ForUserTypes;
            q.ListId = rq.Type != QuestionType.Boolean && rq.ListId is int l && listItems.ContainsKey(l) ? l : null;
            if (q.ListId is int listId) { ListOptions.Apply(q, listItems[listId], rq.ListItems); continue; }
            var reqOpts = rq.Type == QuestionType.Boolean ? [] : (rq.Options ?? []).Where(o => !string.IsNullOrWhiteSpace(o.Text)).ToList();
            foreach (var o in q.Options.Where(o => !o.IsDeleted && reqOpts.All(r => r.Id != o.Id)).ToList()) { o.IsDeleted = true; o.DeletedAt = now; }
            for (var j = 0; j < reqOpts.Count; j++)
            {
                var ro = reqOpts[j];
                var o = ro.Id == null ? null : q.Options.FirstOrDefault(x => x.Id == ro.Id);
                if (o == null) { o = new PostQuestionOption(); q.Options.Add(o); }
                o.Text = ro.Text.Trim(); o.SortOrder = j; o.ListItemId = null;
            }
        }
        await db.SaveChangesAsync();
    }

    /// <summary>Some of these documents weren't uploaded by the signed-in member (editors attach only their own).</summary>
    private async Task<bool> NotOwnUploadsAsync(List<int> ids)
    {
        ids = ids.Distinct().ToList();
        return ids.Count > 0 && await db.Documents.CountAsync(d => ids.Contains(d.Id) && d.UploadedByUserId == Me.Id) != ids.Count;
    }

    // ───────────── Editors ─────────────

    /// <summary>Content Writer: the members allowed to edit this post.</summary>
    [HttpGet("{id:int}/editors")]
    public async Task<IActionResult> Editors(int id)
    {
        if (!Me.Has(SystemRoles.ContentWriter)) return Forbidden();
        return Ok(await db.PostEditors.AsNoTracking().Where(e => e.PostId == id).OrderBy(e => e.User.DisplayName)
            .Select(e => new { e.UserId, e.User.DisplayName, e.User.UserType, e.CreatedAt }).ToListAsync());
    }

    /// <summary>
    /// Content Writer: lets a member edit this post (its text, audience, questions and attachments). They don't see its
    /// answers or who has read it, and can't publish or delete it.
    /// </summary>
    [HttpPost("{id:int}/editors/{userId:int}")]
    public async Task<IActionResult> AddEditor(int id, int userId)
    {
        if (!Me.Has(SystemRoles.ContentWriter)) return Forbidden();
        if (!await db.Posts.AnyAsync(p => p.Id == id)) return NotFound();
        if (!await db.Users.AnyAsync(u => u.Id == userId && u.IsActive && !u.IsDeleted && u.ApprovedAt != null && !u.IsContactOnly))
            return Problem400("Choose an active member.");
        if (!await db.PostEditors.AnyAsync(e => e.PostId == id && e.UserId == userId))
        {
            db.PostEditors.Add(new PostEditor { PostId = id, UserId = userId, AddedByUserId = Me.Id });
            await db.SaveChangesAsync();
            await audit.LogAsync("PostEditorAdded", "Post", id, userId.ToString());
        }
        return NoContent();
    }

    /// <summary>Content Writer: stops a member editing this post.</summary>
    [HttpDelete("{id:int}/editors/{userId:int}")]
    public async Task<IActionResult> RemoveEditor(int id, int userId)
    {
        if (!Me.Has(SystemRoles.ContentWriter)) return Forbidden();
        var rows = await db.PostEditors.Where(e => e.PostId == id && e.UserId == userId).ToListAsync();
        if (rows.Count == 0) return NotFound();
        db.PostEditors.RemoveRange(rows); // soft delete
        await db.SaveChangesAsync();
        await audit.LogAsync("PostEditorRemoved", "Post", id, userId.ToString());
        return NoContent();
    }

    /// <summary>Content Writer: deletes a post (hidden, not erased).</summary>
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        if (!Me.Has(SystemRoles.ContentWriter)) return Forbidden();
        var post = await db.Posts.FirstOrDefaultAsync(p => p.Id == id);
        if (post == null) return NotFound();
        db.Posts.Remove(post); // soft delete
        await db.SaveChangesAsync();
        return NoContent();
    }

    /// <summary>"I've read this" acknowledgement. Posts with questions are confirmed by answering them instead.</summary>
    [HttpPost("{id:int}/rsvp")]
    public async Task<IActionResult> MarkRead(int id)
    {
        var post = await db.Posts.FindAsync(id);
        if (post == null || !access.CanViewPost(post)) return NotFound();
        var t = Me.Type;
        if (await db.PostQuestions.AnyAsync(q => q.PostId == id && (q.ForUserTypes == UserType.None || (q.ForUserTypes & t) != 0)))
            return Problem400("Answer the questions to confirm you've read this post.");
        if (!await db.PostRsvps.AnyAsync(r => r.PostId == id && r.UserId == Me.Id))
        {
            db.PostRsvps.Add(new PostRsvp { PostId = id, UserId = Me.Id });
            await db.SaveChangesAsync();
        }
        return NoContent();
    }

    /// <summary>Who has and hasn't confirmed reading (Content Writers).</summary>
    [HttpGet("{id:int}/rsvps")]
    public async Task<IActionResult> Rsvps(int id)
    {
        if (!Me.Has(SystemRoles.ContentWriter)) return Forbidden();
        var post = await db.Posts.FindAsync(id);
        if (post == null) return NotFound();
        var read = await db.PostRsvps.Where(r => r.PostId == id).Select(r => new { r.UserId, r.User.DisplayName, r.RsvpAt }).ToListAsync();
        var audience = await db.Users.Where(u => u.IsActive && !u.IsDeleted).OfTypes(post.Audience)
            .Select(u => new { u.Id, u.DisplayName }).ToListAsync();
        return Ok(new { read, notRead = audience.Where(a => read.All(r => r.UserId != a.Id)) });
    }
}
