using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ScoutPages.Api.Services;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Enums;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Controllers;

/// <summary>
/// Pages: posts a Content Writer marked as a page. One with a slug is at /pages/{slug}; one without is shown at the top
/// of the home page. Open to visitors who aren't signed in for public pages; members see the pages they could see as
/// posts (published, public or for their member type). Pages are written and edited like posts (PostsController).
/// </summary>
[Route("api/pages")]
public class PagesController(AppDbContext db) : ApiControllerBase
{
    private bool Member => Me.IsAuthenticated && Me.IsApproved;

    private IQueryable<Post> Visible()
    {
        var now = DateTime.UtcNow;
        var q = db.Posts.AsNoTracking().Where(p => p.IsPage);
        if (Member && Me.Has(SystemRoles.ContentWriter)) return q;
        // Published and within its show-on / hide-after dates.
        q = q.Where(p => p.IsPublished && (p.ShowOn == null || p.ShowOn <= now) && (p.HideAfter == null || p.HideAfter > now));
        if (!Member) return q.Where(p => p.IsPublic);
        var t = Me.Type; var me = Me.Id;
        return q.Where(p => (p.IsPublic || p.AuthorUserId == me || p.Audience == UserType.None || (p.Audience & t) != 0));
    }

    /// <summary>Visitors get only public attachments; members get them all (as on posts).</summary>
    private IQueryable<object> Shape(IQueryable<Post> pages)
    {
        var all = Member; var now = DateTime.UtcNow;
        return pages.Select(p => new
        {
            p.Id, p.Title, p.Description, p.PageSlug, p.IsPublished, p.IsPublic, p.CreatedAt, p.ShowOn, p.HideAfter,
            isVisible = p.IsPublished && (p.ShowOn == null || p.ShowOn <= now) && (p.HideAfter == null || p.HideAfter > now),
            focusDocumentId = p.Documents.Any(d => d.DocumentId == p.FocusDocumentId
                && (all || d.Document.IsPublic || (d.Document.Visibility & DocumentVisibility.Public) != 0)) ? p.FocusDocumentId : null,
            documents = p.Documents.Where(d => all || d.Document.IsPublic || (d.Document.Visibility & DocumentVisibility.Public) != 0)
                .Select(d => new { d.Document.Id, d.Document.Title, d.Document.FileName, d.Document.ContentType }),
            hasQuestions = p.Questions.Any(),
        });
    }

    /// <summary>The pages with an address you can see (title and slug), by title.</summary>
    [HttpGet]
    public async Task<IActionResult> List()
    {
        var now = DateTime.UtcNow;
        return Ok(await Visible().Where(p => p.PageSlug != null).OrderBy(p => p.Title).Select(p => new
        {
            p.Id, p.Title, p.PageSlug, p.IsPublished,
            isVisible = p.IsPublished && (p.ShowOn == null || p.ShowOn <= now) && (p.HideAfter == null || p.HideAfter > now),
        }).ToListAsync());
    }

    /// <summary>Home page content: the pages without a slug you can see, oldest first (so they keep their order).</summary>
    [HttpGet("home")]
    public async Task<IActionResult> Home() =>
        Ok(await Shape(Visible().Where(p => p.PageSlug == null).OrderBy(p => p.CreatedAt).ThenBy(p => p.Id)).ToListAsync());

    /// <summary>The page at /pages/{slug}, if you can see it.</summary>
    [HttpGet("{slug}")]
    public async Task<IActionResult> Get(string slug)
    {
        var s = slug.Trim().ToLowerInvariant();
        var page = await Shape(Visible().Where(p => p.PageSlug == s)).FirstOrDefaultAsync();
        return page == null ? NotFound(new { error = "There's no page here, or you need to sign in to see it." }) : Ok(page);
    }
}
