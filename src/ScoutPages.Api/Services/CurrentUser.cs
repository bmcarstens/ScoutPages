using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Enums;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Services;

/// <summary>
/// The signed-in user, loaded fresh from the database on every request so role changes and
/// deactivation take effect immediately (tokens alone are never trusted for permissions).
/// </summary>
public class CurrentUser
{
    public User? User { get; private set; }
    public HashSet<string> Roles { get; private set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The System Manager emulating this user, if any.</summary>
    public User? EmulatedBy { get; private set; }
    public int Id => User?.Id ?? throw new UnauthorizedAccessException();
    public bool IsAuthenticated => User != null;
    /// <summary>Approved by a User Manager. Unapproved members get public-level access only.</summary>
    public bool IsApproved => User?.ApprovedAt != null;
    /// <summary>
    /// The member type the user has access as: a registered leader whose Youth Protection Training has lapsed is a Unit
    /// Adult (see YouthProtection). Their actual type is User.UserType.
    /// </summary>
    public UserType Type => User == null ? UserType.None : YouthProtection.EffectiveType(User);
    /// <summary>A registered leader whose Youth Protection Training has lapsed (limited to a Unit Adult's access).</summary>
    public bool YptLapsed => User != null && YouthProtection.Lapsed(User);
    public bool IsLeader => Type == UserType.RegisteredLeader;
    public bool IsAdult => Type is UserType.RegisteredLeader or UserType.ExternalRegisteredLeader or UserType.UnitAdult or UserType.ExternalAdult;

    public bool Has(string role) => Roles.Contains(role);

    public async Task<bool> LoadAsync(ClaimsPrincipal principal, AppDbContext db, CancellationToken ct = default)
    {
        var sub = principal.FindFirstValue(ClaimTypes.NameIdentifier) ?? principal.FindFirstValue("sub");
        if (!int.TryParse(sub, out var id)) return false;
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, ct);
        if (user == null || user.IsDeleted || !user.IsActive) return false;
        // Tokens are revoked when the security stamp changes (deactivation, role edits by User Manager).
        var stamp = principal.FindFirstValue("stamp");
        if (stamp != null && stamp != user.SecurityStamp) return false;
        // A token that was signed out (POST /api/auth/logout) is refused even before it expires.
        if (principal.FindFirstValue("jti") is { } jti && await db.RevokedTokens.AnyAsync(t => t.Jti == jti, ct)) return false;
        // Emulation lasts only while the emulator is still an active System Manager: of this unit, or of the System
        // Admin unit (multi-unit deployments), which is the only reason to look outside the current unit here.
        if (principal.FindFirstValue(TokenService.EmulatedByClaim) is { } emu)
        {
            if (!int.TryParse(emu, out var emuId)) return false;
            string[] anyUnit = [QueryFilters.Tenant];
            EmulatedBy = await db.Users.IgnoreQueryFilters(anyUnit).AsNoTracking().FirstOrDefaultAsync(u => u.Id == emuId && u.IsActive && !u.IsDeleted, ct);
            // A System Manager whose Youth Protection Training has lapsed has only a Unit Adult's roles.
            if (EmulatedBy == null || (YouthProtection.Lapsed(EmulatedBy) && !await db.UserRoleAssignments.IgnoreQueryFilters(anyUnit)
                    .AnyAsync(r => r.UserId == emuId && r.Role.Title == SystemRoles.SystemManager && (r.Role.UserTypes & UserType.UnitAdult) != 0, ct)))
                return false;
            if (!await db.UserRoleAssignments.IgnoreQueryFilters(anyUnit)
                    .AnyAsync(r => r.UserId == emuId && r.OrganizationId == EmulatedBy.OrganizationId && r.Role.Title == SystemRoles.SystemManager, ct))
                return false;
            if (EmulatedBy.OrganizationId != user.OrganizationId
                && !await db.Organizations.AnyAsync(o => o.Id == EmulatedBy.OrganizationId && o.IsSystemAdmin, ct))
                return false;
        }
        User = user;
        // Roles the member's (effective) type can hold: a leader whose Youth Protection Training has lapsed keeps only
        // the roles a Unit Adult can hold.
        var lapsed = YouthProtection.Lapsed(user);
        Roles = (await db.UserRoleAssignments.Where(r => r.UserId == id).Select(r => new { r.Role.Title, r.Role.UserTypes }).ToListAsync(ct))
            .Where(r => !lapsed || (r.UserTypes & UserType.UnitAdult) != 0)
            .Select(r => r.Title).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return true;
    }
}

public partial class CurrentUserMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext ctx, CurrentUser cu, AppDbContext db)
    {
        if (ctx.User.Identity?.IsAuthenticated == true && ctx.User.Identity.AuthenticationType != "External")
        {
            if (!await cu.LoadAsync(ctx.User, db, ctx.RequestAborted))
            {
                ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return;
            }
            if (!cu.IsApproved && !AllowedWhilePending(ctx.Request, cu.Id))
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                await ctx.Response.WriteAsJsonAsync(new { error = "Your account is waiting for a User Manager to approve it.", pendingApproval = true });
                return;
            }
        }
        await next(ctx);
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"^/api/documents/\d+$")]
    private static partial System.Text.RegularExpressions.Regex DocumentPath();

    /// <summary>
    /// What a member waiting for approval may use: sign-in, public content (events, posts, public documents),
    /// lookups and branding, and their own profile so a User Manager has something to review. Nothing else,
    /// including messaging.
    /// </summary>
    private static bool AllowedWhilePending(HttpRequest req, int myId)
    {
        var path = req.Path.Value?.TrimEnd('/') ?? "";
        if (!path.StartsWith("/api", StringComparison.OrdinalIgnoreCase) && !path.StartsWith("/hubs", StringComparison.OrdinalIgnoreCase))
            return true; // the web app's own files
        if (path.StartsWith("/api/auth", StringComparison.OrdinalIgnoreCase) || path.StartsWith("/api/public", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/api/branding", StringComparison.OrdinalIgnoreCase))
            return true;
        var isGet = HttpMethods.IsGet(req.Method);
        if (isGet && path.Equals("/api/lookups", StringComparison.OrdinalIgnoreCase)) return true;
        if (isGet && DocumentPath().IsMatch(path)) return true; // AccessService limits pending members to public documents
        var me = $"/api/users/{myId}";
        if (isGet && path.Equals(me, StringComparison.OrdinalIgnoreCase)) return true;
        if (HttpMethods.IsPut(req.Method) && path.Equals(me + "/profile", StringComparison.OrdinalIgnoreCase)) return true;
        // Their username and email (and confirming it: /api/auth/confirm-email).
        if (HttpMethods.IsPut(req.Method) && path.Equals(me + "/account", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}
