using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using ScoutPages.Api.Hubs;
using ScoutPages.Api.Services;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Enums;
using ScoutPages.Core.Interfaces;
using ScoutPages.Core.Models;
using ScoutPages.Infrastructure.Data;

namespace ScoutPages.Api.Controllers;

[Authorize, Route("api/users")]
public class UsersController(AppDbContext db, AccessService access, IDocumentStorage storage, Audit audit,
    UserManager<User> userManager, IHubContext<MessagingHub> hub, AppSettings settings, Notifier notifier, BrandingStore branding,
    EmailConfirmation confirmation, ContactInvitations contactInvites) : ApiControllerBase
{
    /// <summary>Member directory (names only) for pickers: channel members, emergency contacts, etc.</summary>
    [HttpGet("directory")]
    public async Task<IActionResult> Directory() =>
        Ok(await db.Users.AsNoTracking().Where(u => !u.IsDeleted && u.IsActive && u.ApprovedAt != null).OrderBy(u => u.DisplayName)
            .Select(u => new { u.Id, u.DisplayName, u.UserType, u.PhotoDocumentId, unit = u.Unit!.Name }).ToListAsync());

    /// <summary>
    /// Member roster: Registered Leaders, User Managers, Health Officers and System Managers (to pick someone to
    /// emulate). Health form type/date are shown; only Health Officers get the download flag. A youth member's email and
    /// phone are left out except for User Managers and Youth Protection Officers (their age is given instead).
    /// </summary>
    [HttpGet("roster")]
    public async Task<IActionResult> Roster([FromQuery] bool includeInactive = false)
    {
        if (!Me.IsLeader && !Me.Has(SystemRoles.UserManager) && !Me.Has(SystemRoles.HealthOfficer) && !Me.Has(SystemRoles.SystemManager))
            return Forbidden();
        var canHealth = Me.Has(SystemRoles.HealthOfficer);
        var seesYouth = YouthPrivacy.SeesYouthContact(Me);
        var q = db.Users.AsNoTracking().Where(u => !u.IsDeleted);
        var isUm = Me.Has(SystemRoles.UserManager);
        var now = DateTimeOffset.UtcNow;
        if (!includeInactive) q = q.Where(u => u.IsActive);
        var rows = await q.OrderBy(u => u.UserType).ThenBy(u => u.DisplayName).Select(u => new
        {
            u.Id, u.DisplayName, u.Email, u.Phone, u.UserType, u.IsActive, u.IsTestAccount, isApproved = u.ApprovedAt != null, u.ScoutAccountId,
            u.IsContactOnly, u.EmailConfirmed, u.DateOfBirth, u.PhotoDocumentId,
            // Without a photo: the icon of their highest position, as on the profile card.
            positionIcon = u.Positions.Where(p => p.Position.IconVersion != null).OrderBy(p => p.Position.Ordinal).ThenBy(p => p.Position.Title)
                .Select(p => new { p.PositionId, p.Position.IconVersion }).FirstOrDefault(),
            rank = u.UserType == UserType.Scout ? u.Rank!.Title : null, u.RankId, rankIcon = u.Rank!.IconVersion, unit = u.Unit!.Name,
            swimClassification = u.SwimClassification!.Title, u.SwimClassificationDate,
            u.HealthFormTypeId, healthFormType = u.HealthFormType == null ? null : (u.HealthFormType.ShortTitle ?? u.HealthFormType.Title),
            u.HealthDocumentDate, hasHealthDocument = u.HealthDocumentId != null, u.LockoutEnd,
        }).ToListAsync();
        return Ok(rows.Select(r =>
        {
            var hidden = r.UserType == UserType.Scout && !seesYouth;
            return new
            {
                r.Id, r.DisplayName, email = hidden ? null : r.Email, phone = hidden ? null : r.Phone, contactHidden = hidden,
                r.PhotoDocumentId,
                positionIconUrl = r.PhotoDocumentId == null && r.positionIcon != null ? ImageSniffer.IconUrl("positions", r.positionIcon.PositionId, r.positionIcon.IconVersion) : null,
                // Birthday: a youth member's only for User Managers and Youth Protection Officers; everyone gets the age.
                dateOfBirth = hidden ? null : r.DateOfBirth, age = YouthPrivacy.Age(r.DateOfBirth),
                r.UserType, r.IsActive, r.IsTestAccount, r.isApproved, r.IsContactOnly, r.EmailConfirmed, r.ScoutAccountId, r.rank,
                rankIconUrl = r.rank != null && r.RankId != null ? ImageSniffer.IconUrl("ranks", r.RankId.Value, r.rankIcon) : null, r.unit,
                r.swimClassification, r.SwimClassificationDate, r.HealthFormTypeId, r.healthFormType, r.HealthDocumentDate,
                canDownloadHealth = canHealth && r.hasHealthDocument,
                // Locked out after too many wrong passwords or codes (User Managers only, who can unlock it).
                locked = isUm && r.LockoutEnd > now,
            };
        }));
    }

    /// <summary>Profile card for any signed-in, approved member: name, photo, rank and positions only.</summary>
    [HttpGet("{id:int}/card")]
    public async Task<IActionResult> Card(int id)
    {
        var card = await db.Users.AsNoTracking()
            .Where(u => u.Id == id && !u.IsDeleted && u.IsActive && u.ApprovedAt != null)
            .Select(u => new
            {
                u.Id, u.DisplayName, u.PhotoDocumentId, isScout = u.UserType == UserType.Scout, u.RankId, u.DateOfBirth,
                rank = u.Rank!.Title, rankIcon = u.Rank!.IconVersion, u.UnitId, unit = u.Unit!.Name, unitIcon = u.Unit!.IconVersion,
                positions = u.Positions.OrderBy(p => p.Position.Ordinal).ThenBy(p => p.Position.Title).Select(p => new { p.PositionId, p.Position.Title, p.Position.IconVersion }).ToList(),
                awards = u.Awards.OrderByDescending(a => a.DateEarned).Select(a => new { a.AwardId, a.Award.Title, a.DateEarned, a.Award.IconVersion }).ToList(),
                u.MemberRecord, u.UserType, u.YptExpiresOn,
            }).FirstOrDefaultAsync();
        if (card == null) return NotFound();
        var record = MemberRecord.Parse(card.MemberRecord);
        return Ok(new
        {
            card.Id, card.DisplayName, card.PhotoDocumentId, isYouth = card.isScout,
            // A youth member's age (never their birthday or contact details).
            age = card.isScout ? YouthPrivacy.Age(card.DateOfBirth) : null,
            // No photo: the icon of their highest position (positions are in order, highest first).
            positionIconUrl = card.PhotoDocumentId == null ? card.positions.Where(p => p.IconVersion != null)
                .Select(p => ImageSniffer.IconUrl("positions", p.PositionId, p.IconVersion)).FirstOrDefault() : null,
            rank = card.isScout ? card.rank : null,
            rankIconUrl = card.isScout && card.RankId != null ? ImageSniffer.IconUrl("ranks", card.RankId.Value, card.rankIcon) : null,
            card.unit, unitIconUrl = card.UnitId != null ? ImageSniffer.IconUrl("units", card.UnitId.Value, card.unitIcon) : null,
            positions = card.positions.Select(p => new { p.Title, iconUrl = ImageSniffer.IconUrl("positions", p.PositionId, p.IconVersion) }),
            awards = card.awards.Select(a => new { a.Title, a.DateEarned, iconUrl = ImageSniffer.IconUrl("awards", a.AwardId, a.IconVersion) }),
            // From a remote system (Scoutbook), synced by a System Manager: completed items only (see MemberRecord).
            memberRecord = record == null ? null : new
            {
                record.Source, record.SyncedAt, record.Rank,
                ranks = record.Ranks, meritBadges = record.MeritBadges, awards = record.Awards, positions = record.Positions,
            },
            // Youth Protection Training: adults only, for the member, leaders, User Managers and Youth Protection Officers.
            ypt = card.isScout || !(id == Me.Id || Me.IsLeader || Me.Has(SystemRoles.UserManager) || IsYpo) ? null
                : YptView(card.UserType, card.YptExpiresOn, null),
        });
    }

    /// <summary>A member's full profile: the member, their guardians, User Managers, leaders and Health Officers. Others get 403 (use /card).</summary>
    [HttpGet("{id:int}")]
    public async Task<IActionResult> Get(int id)
    {
        var full = await access.CanActForUserAsync(id);
        // Health Officers open member pages to keep health forms and swim tests up to date.
        var isHealthOfficer = Me.Has(SystemRoles.HealthOfficer);
        if (!full && !Me.IsLeader && !isHealthOfficer) return Forbidden();
        var u = await db.Users.AsNoTracking()
            .Include(x => x.SwimClassification)
            .Include(x => x.RoleAssignments).ThenInclude(r => r.Role)
            .FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
        if (u == null) return NotFound();
        // Rank, positions and awards are projected so their icon images aren't loaded, only the icon versions.
        var unitRow = await db.Units.Where(x => x.Id == u.UnitId).Select(x => new { x.Id, x.Name, x.IconVersion }).FirstOrDefaultAsync();
        var healthForm = u.HealthFormTypeId == null ? null
            : await db.HealthFormTypes.Where(h => h.Id == u.HealthFormTypeId).Select(h => new { h.Title, h.ShortTitle, h.Url }).FirstOrDefaultAsync();
        var rank = u.UserType != UserType.Scout ? null : await db.Ranks.Where(r => r.Id == u.RankId).Select(r => new { r.Id, r.Title, r.IconVersion }).FirstOrDefaultAsync();
        var userPositions = await db.UserPositions.AsNoTracking().Where(p => p.UserId == id)
            .OrderBy(p => p.Position.Ordinal).ThenBy(p => p.Position.Title)
            .Select(p => new { p.Id, p.PositionId, p.Position.Title, p.Position.OrgType, p.Position.IconVersion }).ToListAsync();
        var userAwards = await db.UserAwards.AsNoTracking().Where(a => a.UserId == id).OrderByDescending(a => a.DateEarned)
            .Select(a => new { a.Id, a.AwardId, a.Award.Title, a.DateEarned, a.Notes, a.Award.IconVersion }).ToListAsync();
        var rels = await db.UserRelationships.AsNoTracking().Where(r => r.UserId == id || r.RelatedUserId == id)
            .Select(r => new { r.Id, r.Type, r.UserId, userName = r.User.DisplayName, r.RelatedUserId, relatedName = r.RelatedUser.DisplayName,
                relatedPhone = r.RelatedUser.Phone, relatedEmail = r.RelatedUser.Email, relatedType = r.RelatedUser.UserType,
                relatedContactOnly = r.RelatedUser.IsContactOnly }).ToListAsync();
        // Youth Protection: a youth member's email, phone and birthday are for themselves, their guardians (full), User
        // Managers and Youth Protection Officers; everyone else sees their age.
        var seesYouth = YouthPrivacy.SeesYouthContact(Me);
        var youthHidden = u.UserType == UserType.Scout && !full && !seesYouth;
        var seesAllergies = await access.CanSeeAllergiesAsync(id);
        var pending = await PendingRelationships()
            .Where(r => r.UserId == id || r.RelatedUserId == id)
            .Select(r => new { r.Id, r.Type, r.UserId, userName = r.User.DisplayName, r.RelatedUserId, relatedName = r.RelatedUser.DisplayName, r.CreatedAt })
            .ToListAsync();
        return Ok(new
        {
            u.Id, email = youthHidden ? null : u.Email, u.DisplayName, phone = youthHidden ? null : u.Phone, contactHidden = youthHidden,
            u.UserType, u.IsActive, u.PhotoDocumentId, u.TimeZone,
            // Gender is for youth safety (leadership coverage and grouping at events): the member, their guardians,
            // User Managers and Youth Protection Officers only.
            gender = full || seesYouth ? u.Gender : null,
            // Sign-in details: the member, their guardians and User Managers.
            userName = full ? u.UserName : null, emailConfirmed = full || seesYouth || Me.IsLeader ? u.EmailConfirmed : (bool?)null,
            u.IsContactOnly, age = YouthPrivacy.Age(u.DateOfBirth),
            positionIconUrl = u.PhotoDocumentId == null ? userPositions.Where(p => p.IconVersion != null)
                .Select(p => ImageSniffer.IconUrl("positions", p.PositionId, p.IconVersion)).FirstOrDefault() : null,
            isApproved = u.ApprovedAt != null, u.ApprovedAt,
            // Home address: the member and User Managers only; allergies: the member and Health Officers (see AccessService).
            address = access.CanSeeAddress(id) ? u.Address : null, addressHidden = !access.CanSeeAddress(id),
            dateOfBirth = !youthHidden && (full || Me.IsLeader || isHealthOfficer || seesYouth) ? u.DateOfBirth : null,
            allergies = seesAllergies ? u.Allergies : null, allergiesHidden = !seesAllergies, canEditAllergies = access.CanSeeAllergiesDirectly(id),
            scoutAccountId = full || Me.IsLeader ? u.ScoutAccountId : null,
            canEditSwim = Me.Has(SystemRoles.UserManager) || isHealthOfficer,
            // Youth Protection Training: adults only, for the member, their guardians, leaders, User Managers and Youth
            // Protection Officers. Only a Youth Protection Officer changes it.
            ypt = u.UserType == UserType.Scout || !(full || Me.IsLeader || seesYouth) ? null : YptView(u.UserType, u.YptExpiresOn, u),
            canEditYpt = u.UserType != UserType.Scout && IsYpo,
            u.RankId, rank = rank?.Title, rankIconUrl = rank == null ? null : ImageSniffer.IconUrl("ranks", rank.Id, rank.IconVersion),
            u.UnitId, unit = unitRow?.Name, unitIconUrl = unitRow == null ? null : ImageSniffer.IconUrl("units", unitRow.Id, unitRow.IconVersion),
            u.SwimClassificationId, swimClassification = u.SwimClassification?.Title, u.SwimClassificationDate,
            u.HealthFormTypeId, healthFormType = healthForm?.ShortTitle ?? healthForm?.Title, healthFormTitle = healthForm?.Title,
            u.HealthDocumentDate, hasHealthForm = u.HealthDocumentId != null,
            canViewHealth = u.HealthDocumentId != null && await access.CanViewHealthAsync(id),
            hasInsuranceCard = u.InsuranceDocumentId != null,
            canViewInsurance = u.InsuranceDocumentId != null && await access.CanViewHealthAsync(id),
            canUploadHealth = await access.CanUploadHealthForAsync(id),
            // Two-step verification: for the member and User Managers (who can reset it).
            mfaEnabled = id == Me.Id || Me.Has(SystemRoles.UserManager) ? MfaService.Required(u) : (bool?)null,
            // Locked out after too many wrong passwords or codes (User Managers only): until when.
            lockedUntil = Me.Has(SystemRoles.UserManager) && u.LockoutEnd > DateTimeOffset.UtcNow ? u.LockoutEnd : null,
            canEdit = full,
            // Only while that person is still a confirmed guardian or emergency contact.
            primaryContactUserId = rels.Any(r => r.UserId == id && r.RelatedUserId == u.PrimaryContactUserId
                && r.Type is RelationshipType.Guardian or RelationshipType.EmergencyContact) ? u.PrimaryContactUserId : null,
            positions = userPositions.Select(p => new { p.Id, p.PositionId, p.Title, p.OrgType, iconUrl = ImageSniffer.IconUrl("positions", p.PositionId, p.IconVersion) }),
            awards = userAwards.Select(a => new { a.Id, a.AwardId, a.Title, a.DateEarned, a.Notes, iconUrl = ImageSniffer.IconUrl("awards", a.AwardId, a.IconVersion) }),
            roles = u.RoleAssignments.Select(r => new { r.RoleId, r.Role.Title }),
            guardians = rels.Where(r => r.Type == RelationshipType.Guardian && r.UserId == id)
                .Select(r => new { r.Id, userId = r.RelatedUserId, name = r.relatedName }),
            scouts = rels.Where(r => r.Type == RelationshipType.Guardian && r.RelatedUserId == id)
                .Select(r => new { r.Id, userId = r.UserId, name = r.userName }),
            emergencyContacts = rels.Where(r => r.Type == RelationshipType.EmergencyContact && r.UserId == id)
                .Select(r =>
                {
                    var hide = r.relatedType == UserType.Scout && !seesYouth && r.RelatedUserId != Me.Id;
                    return new { r.Id, userId = r.RelatedUserId, name = r.relatedName, phone = hide ? null : r.relatedPhone, email = hide ? null : r.relatedEmail,
                        isContactOnly = r.relatedContactOnly };
                }),
            // The people this member is the (confirmed) emergency contact for.
            emergencyContactFor = rels.Where(r => r.Type == RelationshipType.EmergencyContact && r.RelatedUserId == id)
                .Select(r => new { r.Id, r.UserId, name = r.userName }),
            // Requests this member made that the other person hasn't answered yet.
            pendingOutgoing = pending.Where(r => r.UserId == id)
                .Select(r => new { r.Id, r.Type, userId = r.RelatedUserId, name = r.relatedName, r.CreatedAt }),
            // Requests waiting for this member to confirm or decline.
            pendingIncoming = pending.Where(r => r.RelatedUserId == id)
                .Select(r => new { r.Id, r.Type, r.UserId, name = r.userName, r.CreatedAt, canRespond = id == Me.Id }),
        });
    }

    /// <summary>
    /// A member's first confirmed guardian or emergency contact becomes their primary emergency contact (when they
    /// don't have one, or the one they had is no longer linked).
    /// </summary>
    private async Task MakePrimaryIfFirstAsync(int userId, int relatedUserId)
    {
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == userId);
        if (u == null) return;
        var current = u.PrimaryContactUserId;
        if (current != null && await db.UserRelationships.AnyAsync(r => r.UserId == userId && r.RelatedUserId == current)) return;
        u.PrimaryContactUserId = relatedUserId;
        await db.SaveChangesAsync();
    }

    public record PrimaryContactRequest(int? UserId);

    /// <summary>
    /// Sets (or clears, with null) the member's primary emergency contact: one of their confirmed guardians or emergency
    /// contacts. The member, their guardian or a User Manager.
    /// </summary>
    [HttpPut("{id:int}/primary-contact")]
    public async Task<IActionResult> SetPrimaryContact(int id, [FromBody] PrimaryContactRequest req)
    {
        if (!await access.CanActForUserAsync(id)) return Forbidden();
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
        if (u == null) return NotFound();
        if (req.UserId is int c && !await db.UserRelationships.AnyAsync(r => r.UserId == id && r.RelatedUserId == c
                && (r.Type == RelationshipType.Guardian || r.Type == RelationshipType.EmergencyContact)))
            return Problem400("Choose one of this member's guardians or emergency contacts.");
        u.PrimaryContactUserId = req.UserId;
        await db.SaveChangesAsync();
        await audit.LogAsync("PrimaryContactSet", "User", id, req.UserId?.ToString());
        return NoContent();
    }

    /// <summary>
    /// User Manager: turns off a member's two-step verification (they lost their phone or recovery codes), so they can
    /// sign in with their password and set it up again. The member is emailed; it's in the audit log.
    /// </summary>
    [HttpPost("{id:int}/mfa/reset")]
    public async Task<IActionResult> ResetMfa(int id)
    {
        if (!Me.Has(SystemRoles.UserManager) || Me.EmulatedBy != null) return Forbidden();
        var u = await userManager.FindByIdAsync(id.ToString());
        if (u == null || u.IsDeleted) return NotFound();
        if (await HigherRoleGuardAsync(id) is { } outranked) return outranked;
        if (!MfaService.Required(u)) return Problem400("Two-step verification is already off for this member.");
        await HttpContext.RequestServices.GetRequiredService<MfaService>().DisableAsync(u, Me.User!.DisplayName);
        await audit.LogAsync("MfaReset", "User", id, $"by {Me.User!.DisplayName}");
        return NoContent();
    }

    /// <summary>
    /// User Manager: unlocks a member who was locked out after too many wrong passwords or codes, so they can try again
    /// now instead of waiting. The failed-attempt count starts over. It's in the audit log.
    /// </summary>
    [HttpPost("{id:int}/unlock")]
    public async Task<IActionResult> Unlock(int id)
    {
        if (!Me.Has(SystemRoles.UserManager) || Me.EmulatedBy != null) return Forbidden();
        var u = await userManager.FindByIdAsync(id.ToString());
        if (u == null || u.IsDeleted) return NotFound();
        if (await HigherRoleGuardAsync(id) is { } outranked) return outranked;
        if (!(u.LockoutEnd > DateTimeOffset.UtcNow)) return Problem400("This account isn't locked.");
        await userManager.SetLockoutEndDateAsync(u, null);
        await userManager.ResetAccessFailedCountAsync(u);
        await audit.LogAsync("AccountUnlocked", "User", id, $"by {Me.User!.DisplayName}");
        return NoContent();
    }

    public record AllergiesUpdate(string? Allergies);

    /// <summary>
    /// The member themself or a Health Officer: the member's allergies (blank clears them). Only they can see allergies
    /// (see AccessService.CanSeeAllergiesAsync), so only they change them.
    /// </summary>
    [HttpPut("{id:int}/allergies")]
    public async Task<IActionResult> UpdateAllergies(int id, [FromBody] AllergiesUpdate req)
    {
        if (!access.CanSeeAllergiesDirectly(id)) return Forbidden("Only the member and Health Officers can change allergies.");
        if (req.Allergies?.Trim().Length > 1000) return Problem400("Allergies can be at most 1000 characters.");
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
        if (u == null) return NotFound();
        u.Allergies = string.IsNullOrWhiteSpace(req.Allergies) ? null : req.Allergies.Trim();
        await db.SaveChangesAsync();
        return Ok(new { u.Allergies });
    }

    public record EmailPreferences(bool Events, bool Posts, bool Equipment, bool Messages = true);

    /// <summary>
    /// Your automatic email: true means you get it. Events (new events, RSVP reminders), Posts (new posts, read-and-confirm
    /// reminders), Equipment (checkout and check-in receipts, return reminders), Messages (unread messages in reminders).
    /// Email people send you, and account email
    /// (sign-in, approval), always comes.
    /// </summary>
    [HttpGet("me/email-preferences")]
    public async Task<IActionResult> GetEmailPreferences()
    {
        var off = await db.Users.Where(u => u.Id == Me.Id).Select(u => u.EmailOptOut).FirstAsync();
        return Ok(new EmailPreferences((off & EmailTopic.Events) == 0, (off & EmailTopic.Posts) == 0, (off & EmailTopic.Equipment) == 0,
            (off & EmailTopic.Messages) == 0));
    }

    /// <summary>Changes your automatic email (see GET me/email-preferences).</summary>
    [HttpPut("me/email-preferences")]
    public async Task<IActionResult> SaveEmailPreferences([FromBody] EmailPreferences req)
    {
        var u = await db.Users.FirstAsync(u => u.Id == Me.Id);
        u.EmailOptOut = (req.Events ? 0 : EmailTopic.Events) | (req.Posts ? 0 : EmailTopic.Posts) | (req.Equipment ? 0 : EmailTopic.Equipment)
            | (req.Messages ? 0 : EmailTopic.Messages);
        await db.SaveChangesAsync();
        await audit.LogAsync("EmailPreferencesChanged", "User", u.Id, $"off={u.EmailOptOut}");
        return NoContent();
    }

    public record ProfileUpdate(string? DisplayName, string? Phone, string? Address, string? TimeZone, DateOnly? DateOfBirth, string? Gender, int? UnitId,
        string? Allergies, string? ScoutAccountId = null);

    /// <summary>
    /// Self, guardian (for their scout), or User Manager: basic profile fields. The address is saved only by those who can
    /// see it (the member and User Managers) and allergies only by the member and Health Officers; for anyone else the
    /// stored value is kept whatever is sent (they were shown nothing, so a blank isn't a "clear").
    /// </summary>
    [HttpPut("{id:int}/profile")]
    public async Task<IActionResult> UpdateProfile(int id, [FromBody] ProfileUpdate req)
    {
        if (!await access.CanActForUserAsync(id)) return Forbidden();
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
        if (u == null) return NotFound();
        if (string.IsNullOrWhiteSpace(req.DisplayName)) return Problem400("Display name is required.");
        if (u.UserType is UserType.Scout or UserType.RegisteredLeader && req.DateOfBirth == null)
            return Problem400("Date of birth is required.");
        if (u.UserType is UserType.Scout or UserType.RegisteredLeader && string.IsNullOrWhiteSpace(req.Gender))
            return Problem400("Gender is required.");
        if (req.Allergies?.Trim().Length > 1000) return Problem400("Allergies can be at most 1000 characters.");
        if (req.ScoutAccountId?.Trim().Length > 50) return Problem400($"{branding.Current.MemberIdLabel} can be at most 50 characters.");
        var unitChanged = u.UnitId != req.UnitId;
        if (unitChanged)
        {
            // The den/patrol decides which group channels the member is in (youth patrols included), so only a User Manager
            // moves someone to another one; everyone else's saves send back the one they have.
            if (!Me.Has(SystemRoles.UserManager)) return Forbidden($"Only a User Manager can change the {UnitTypes.Get(UnitType).Words.Group}.");
            if (req.UnitId != null && !await db.Units.AnyAsync(x => x.Id == req.UnitId && x.OrgType == UnitType))
                return Problem400($"Choose a {UnitTypes.Get(UnitType).Words.Group} of this unit.");
        }
        u.DisplayName = req.DisplayName.Trim(); u.Phone = req.Phone; u.TimeZone = req.TimeZone;
        if (access.CanSeeAddress(id)) u.Address = req.Address;
        u.DateOfBirth = req.DateOfBirth; u.Gender = string.IsNullOrWhiteSpace(req.Gender) ? null : req.Gender.Trim(); u.UnitId = req.UnitId;
        if (access.CanSeeAllergiesDirectly(id)) u.Allergies = string.IsNullOrWhiteSpace(req.Allergies) ? null : req.Allergies.Trim();
        var memberId = string.IsNullOrWhiteSpace(req.ScoutAccountId) ? null : req.ScoutAccountId.Trim();
        if (memberId != u.ScoutAccountId?.Trim())
        {
            // Scoutbook sync matches members by this ID (their training dates and records), so once it's set only a User
            // Manager changes it, and no two members share one.
            if (u.ScoutAccountId != null && !Me.Has(SystemRoles.UserManager))
                return Forbidden($"Only a User Manager can change a {branding.Current.MemberIdLabel} once it's set.");
            if (memberId != null && await db.Users.AnyAsync(x => x.Id != id && !x.IsDeleted && x.ScoutAccountId != null && x.ScoutAccountId.Trim() == memberId))
                return Problem400($"Another member already has {branding.Current.MemberIdLabel} {memberId}. Ask a User Manager if it's yours.");
            u.ScoutAccountId = memberId;
        }
        await db.SaveChangesAsync();
        // A new den/patrol: its channels.
        if (unitChanged) await RefreshChannels(id);
        return NoContent();
    }

    public record AdminUpdate(UserType UserType, int? RankId, bool IsActive, string? Email);

    /// <summary>User Manager only: type, rank, swim classification, active flag.</summary>
    [HttpPut("{id:int}/admin")]
    public async Task<IActionResult> AdminUpdateUser(int id, [FromBody] AdminUpdate req)
    {
        if (!Me.Has(SystemRoles.UserManager)) return Forbidden();
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
        if (u == null) return NotFound();
        if (req.UserType is not (UserType.Scout or UserType.UnitAdult or UserType.RegisteredLeader or UserType.ExternalRegisteredLeader or UserType.ExternalAdult))
            return Problem400("Choose a member type.");
        var typeOrActiveChanged = u.UserType != req.UserType || u.IsActive != req.IsActive;
        var emailChanging = !string.IsNullOrWhiteSpace(req.Email) && !string.Equals(req.Email.Trim(), u.Email, StringComparison.Ordinal);
        if ((emailChanging || u.UserType != req.UserType) && await HigherRoleGuardAsync(id) is { } outranked) return outranked;
        if (u.IsActive && !req.IsActive && await SystemManagerGuardAsync(id) is { } blocked) return blocked;
        if (req.RankId != null && req.RankId != u.RankId && !await db.Ranks.AnyAsync(r => r.Id == req.RankId && r.OrgType == UnitType))
            return Problem400($"Choose a {UnitTypes.Get(UnitType).Name.ToLowerInvariant()} rank.");
        if (emailChanging && await ChangeAccountAsync(u, null, req.Email) is { } emailError) return emailError;
        u.UserType = req.UserType;
        u.RankId = req.UserType == UserType.Scout ? req.RankId : null; // rank only applies to scouts
        if (u.IsActive && !req.IsActive) u.SecurityStamp = Guid.NewGuid().ToString(); // revoke sessions
        u.IsActive = req.IsActive;
        await db.SaveChangesAsync();
        await audit.LogAsync("UserAdminUpdate", "User", id, $"type={req.UserType} active={req.IsActive}");
        if (typeOrActiveChanged) await RefreshChannels(id);
        return NoContent();
    }

    public record AccountUpdate(string? UserName, string? Email);

    /// <summary>
    /// The member, their guardian or a User Manager: the username they sign in with (unique in the unit) and their email.
    /// A new email isn't confirmed: notifications stop until the member opens the link emailed to it. Youth members may
    /// have no email. Not for an emergency contact who hasn't claimed their account.
    /// </summary>
    [HttpPut("{id:int}/account")]
    public async Task<IActionResult> UpdateAccount(int id, [FromBody] AccountUpdate req)
    {
        if (!await access.CanActForUserAsync(id)) return Forbidden();
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
        if (u == null) return NotFound();
        if (u.IsContactOnly) return Problem400("This emergency contact hasn't claimed their account yet. Remove them and add them again to change their email.");
        if (await HigherRoleGuardAsync(id) is { } outranked) return outranked;
        if (await ChangeAccountAsync(u, req.UserName, req.Email ?? "") is { } error) return error;
        return Ok(new { u.UserName, u.Email, u.EmailConfirmed });
    }

    /// <summary>
    /// Changes the username (null: keep it) and email (null: keep it; blank: none, youth only). Saves, audits and sends the
    /// confirmation link. A member changing their own stays signed in; when someone else changes the email, the member's
    /// sessions end (security stamp), so whoever had the account signs in again. The old address is told about a new email,
    /// so a takeover can't happen silently. Null when done.
    /// </summary>
    private async Task<IActionResult?> ChangeAccountAsync(User u, string? userName, string? email)
    {
        var newEmail = email == null ? u.Email : string.IsNullOrWhiteSpace(email) ? null : email.Trim();
        var newName = string.IsNullOrWhiteSpace(userName) ? u.UserName : userName.Trim();
        var emailChanged = !string.Equals(newEmail, u.Email, StringComparison.Ordinal);
        var nameChanged = !string.Equals(newName, u.UserName, StringComparison.Ordinal);
        if (!emailChanged && !nameChanged) return null;
        if (emailChanged && newEmail == null && u.UserType != UserType.Scout) return Problem400("An email is required (it's optional only for youth members).");
        if (nameChanged)
        {
            // An "@" is allowed only for the member's own email (older accounts' usernames are their email).
            if (UserNames.Problem(newName, newEmail) is { } problem) return Problem400(problem);
            if (await UserNames.TakenAsync(db, newName!, u.Id)) return Problem400($"The username {newName} is taken. Choose another.");
        }
        // A username that was the old email follows the email, unless a new username was chosen.
        else if (emailChanged && newEmail != null && string.Equals(u.UserName, u.Email, StringComparison.OrdinalIgnoreCase)
                 && !await UserNames.TakenAsync(db, newEmail, u.Id))
            newName = newEmail;
        var oldEmail = u.Email; var oldName = u.UserName;
        u.UserName = newName;
        var oldStamp = u.SecurityStamp;
        if (emailChanged)
        {
            u.Email = newEmail; u.EmailConfirmed = false;
            if (u.Id != Me.Id) u.SecurityStamp = Guid.NewGuid().ToString(); // someone else changed it: sign the member out
        }
        var saved = await userManager.UpdateAsync(u); // validates (unique username and email) and normalizes
        if (!saved.Succeeded)
        {
            u.UserName = oldName; u.Email = oldEmail; u.SecurityStamp = oldStamp;
            return Problem400(saved.Errors.Select(e => e.Description).ToArray());
        }
        if (nameChanged || !string.Equals(oldName, u.UserName, StringComparison.Ordinal))
            await audit.LogAsync("UsernameChanged", "User", u.Id, $"{oldName} -> {u.UserName}");
        if (emailChanged)
        {
            await audit.LogAsync("EmailChanged", "User", u.Id, $"{oldEmail ?? "none"} -> {u.Email ?? "none"}");
            await confirmation.SendAsync(u);
            // The old address hears about it (it may be the real owner's only warning). Account email: sent even if unconfirmed.
            if (!string.IsNullOrWhiteSpace(oldEmail))
                notifier.Send([oldEmail], "Your email address was changed",
                    $"Hi {u.DisplayName}, the email address on your {branding.Current.SiteName} account was changed from {oldEmail} to {u.Email ?? "none"}"
                    + (u.Id == Me.Id ? "." : $" by {Me.User!.DisplayName}.")
                    + " If you didn't expect this, contact your unit's User Manager or System Manager right away.",
                    account: true, copyGuardians: false);
        }
        return null;
    }

    /// <summary>
    /// User Manager: marks a member's current email as confirmed without the emailed link (for example when they've checked
    /// it with the member in person), so notifications go to it. Audited. The first confirmation also sends the unit's
    /// welcome email, as confirming from the link does. Not for an emergency contact who hasn't claimed their account.
    /// </summary>
    [HttpPost("{id:int}/email/confirm")]
    public async Task<IActionResult> MarkEmailConfirmed(int id, [FromServices] WelcomeMessages welcome)
    {
        if (!Me.Has(SystemRoles.UserManager)) return Forbidden();
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
        if (u == null) return NotFound();
        if (u.IsContactOnly) return Problem400("This emergency contact hasn't claimed their account yet: claiming it confirms their email.");
        if (string.IsNullOrWhiteSpace(u.Email)) return Problem400("This member has no email address.");
        if (u.EmailConfirmed) return NoContent();
        var first = !await db.AuditLogs.AnyAsync(a => a.EntityType == "User" && a.EntityId == id && (a.Action == "EmailConfirmed" || a.Action == "EmailChanged"));
        u.EmailConfirmed = true;
        await db.SaveChangesAsync();
        await audit.LogAsync("EmailConfirmed", "User", id, $"{u.Email} marked confirmed by User Manager {Me.User!.DisplayName}");
        if (first) await welcome.SendAsync(u);
        return NoContent();
    }

    public record NewContactRequest(string? DisplayName, string? Email, string? Phone);

    /// <summary>
    /// The member, their guardian or a User Manager: adds someone who isn't a member here as the member's emergency contact
    /// (a name, and an email and/or phone). It counts straight away. With an email, the person is emailed an invitation
    /// to claim the account made for them (contact-only until then; claiming confirms their email). An email that already
    /// belongs to a member sends that member a request to confirm, as adding them from the list does.
    /// </summary>
    [HttpPost("{id:int}/emergency-contacts")]
    public async Task<IActionResult> AddEmergencyContact(int id, [FromBody] NewContactRequest req)
    {
        if (!await access.CanActForUserAsync(id)) return Forbidden();
        var subject = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id && !u.IsDeleted);
        if (subject == null) return NotFound();
        var name = req.DisplayName?.Trim() ?? "";
        var email = string.IsNullOrWhiteSpace(req.Email) ? null : req.Email.Trim();
        var phone = string.IsNullOrWhiteSpace(req.Phone) ? null : req.Phone.Trim();
        if (name.Length == 0) return Problem400("Enter the contact's name.");
        if (name.Length > 200) return Problem400("The name can be at most 200 characters.");
        if (email == null && phone == null) return Problem400("Enter an email address or a phone number (or both).");
        if (phone?.Length > 50) return Problem400("The phone number can be at most 50 characters.");
        if (email != null && (!System.Net.Mail.MailAddress.TryCreate(email, out var parsed) || parsed.Address != email))
            return Problem400("Enter a valid email address.");

        var isManager = Me.Has(SystemRoles.UserManager) || Me.Has(SystemRoles.SystemManager);
        var existing = email == null ? null : await userManager.FindByEmailAsync(email);
        if (existing is { IsDeleted: false, IsContactOnly: false })
        {
            if (existing.Id == id) return Problem400("A member can't be their own emergency contact.");
            if (!existing.IsActive || existing.ApprovedAt == null) return Problem400($"{email} has an account here that isn't active yet. Add them once a User Manager approves it.");
            // A member already: the usual request (they confirm it), as when picking them from the list.
            return await AddRelationship(id, new RelationshipRequest(existing.Id, RelationshipType.EmergencyContact));
        }

        User contact;
        var created = false;
        if (existing is { IsDeleted: false, IsContactOnly: true })
        {
            contact = existing; // someone else already listed them: the same contact
            if (contact.Phone == null && phone != null) { contact.Phone = phone; await db.SaveChangesAsync(); }
        }
        else
        {
            contact = new User
            {
                IsContactOnly = true, DisplayName = name, Email = email, Phone = phone, UserType = UserType.ExternalAdult,
                UserName = await UserNames.SuggestAsync(db, email, name),
            };
            var result = await userManager.CreateAsync(contact); // no password or sign-in until it's claimed
            if (!result.Succeeded) return Problem400(result.Errors.Select(e => e.Description).ToArray());
            created = true;
        }
        if (await db.UserRelationships.AnyAsync(r => r.UserId == id && r.RelatedUserId == contact.Id && r.Type == RelationshipType.EmergencyContact))
            return Problem400($"{contact.DisplayName} is already an emergency contact for {subject.DisplayName}.");
        db.UserRelationships.Add(new UserRelationship
        {
            UserId = id, RelatedUserId = contact.Id, Type = RelationshipType.EmergencyContact, RequestedByUserId = Me.Id, ConfirmedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();
        await MakePrimaryIfFirstAsync(id, contact.Id);
        await audit.LogAsync(created ? "EmergencyContactCreated" : "RelationshipAdded", "User", id, $"EmergencyContact -> {contact.Id} (contact only)");
        // An invitation to claim the account, unless one is already open.
        var invited = false;
        if (email != null && !await db.Invitations.AnyAsync(i => i.ClaimUserId == contact.Id && i.AcceptedAt == null && i.ExpiresAt > DateTime.UtcNow))
            invited = await contactInvites.SendAsync(contact, Me.User!, isManager) != null;
        return Ok(new { id = contact.Id, contactOnly = true, invited, pending = false });
    }

    public record ActiveUpdate(bool IsActive);

    /// <summary>
    /// User Manager: deactivates a member (they can't sign in, their sessions end, and they drop out of lists and
    /// channels; their records stay) or reactivates them. You can't deactivate yourself.
    /// </summary>
    [HttpPut("{id:int}/active")]
    public async Task<IActionResult> SetActive(int id, [FromBody] ActiveUpdate req)
    {
        if (!Me.Has(SystemRoles.UserManager)) return Forbidden();
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
        if (u == null) return NotFound();
        if (u.IsActive == req.IsActive) return NoContent();
        if (!req.IsActive)
        {
            if (id == Me.Id) return Problem400("You can't deactivate your own account.");
            if (await SystemManagerGuardAsync(id) is { } blocked) return blocked;
            u.SecurityStamp = Guid.NewGuid().ToString(); // revoke sessions
        }
        u.IsActive = req.IsActive;
        await db.SaveChangesAsync();
        await audit.LogAsync(req.IsActive ? "UserReactivated" : "UserDeactivated", "User", id);
        await RefreshChannels(id);
        return NoContent();
    }

    /// <summary>Members waiting for a User Manager's approval (newest first).</summary>
    [HttpGet("pending-approval")]
    public async Task<IActionResult> PendingApproval()
    {
        if (!Me.Has(SystemRoles.UserManager)) return Forbidden();
        return Ok(await db.Users.AsNoTracking().Where(u => !u.IsDeleted && u.ApprovedAt == null && !u.IsContactOnly).OrderByDescending(u => u.CreatedAt)
            .Select(u => new { u.Id, u.DisplayName, u.Email, u.Phone, u.UserType, u.DateOfBirth, rank = u.Rank!.Title, u.CreatedAt })
            .ToListAsync());
    }

    /// <summary>User Manager: gives a new member full access for their member type.</summary>
    [HttpPost("{id:int}/approve")]
    public async Task<IActionResult> Approve(int id)
    {
        if (!Me.Has(SystemRoles.UserManager)) return Forbidden();
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
        if (u == null) return NotFound();
        if (u.ApprovedAt != null) return NoContent();
        u.ApprovedAt = DateTime.UtcNow; u.ApprovedByUserId = Me.Id;
        await db.SaveChangesAsync();
        await audit.LogAsync("UserApproved", "User", id);
        await RefreshChannels(id);
        notifier.Send([u.Email], "Your account is approved",
            $"Hi {u.DisplayName}, a User Manager approved your account. You now have full access for a {UserTypeNames.Of(u.UserType)}.", "/");
        return NoContent();
    }

    public record SwimUpdate(int? SwimClassificationId, DateOnly? SwimClassificationDate);

    /// <summary>User Managers and Health Officers record a member's swim classification and test date.</summary>
    [HttpPut("{id:int}/swim")]
    public async Task<IActionResult> UpdateSwim(int id, [FromBody] SwimUpdate req)
    {
        if (!Me.Has(SystemRoles.UserManager) && !Me.Has(SystemRoles.HealthOfficer)) return Forbidden();
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
        if (u == null) return NotFound();
        if (req.SwimClassificationId != null && !await db.SwimClassifications.AnyAsync(s => s.Id == req.SwimClassificationId))
            return Problem400("Choose a swim classification.");
        if (req.SwimClassificationId != null && req.SwimClassificationDate == null) return Problem400("Enter the date of the swim test.");
        if (req.SwimClassificationDate > DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1))) return Problem400("The swim test date can't be in the future.");
        u.SwimClassificationId = req.SwimClassificationId;
        u.SwimClassificationDate = req.SwimClassificationId == null ? null : req.SwimClassificationDate;
        await db.SaveChangesAsync();
        await audit.LogAsync("SwimClassificationChanged", "User", id, $"classification={req.SwimClassificationId} date={req.SwimClassificationDate}");
        return NoContent();
    }

    private bool IsYpo => Me.Has(SystemRoles.YouthProtectionOfficer);

    /// <summary>Youth Protection Training status (the source and update time for the full profile only).</summary>
    private static object YptView(UserType type, DateOnly? expiresOn, User? full) => new
    {
        expiresOn, status = YouthProtection.Status(expiresOn),
        // A registered leader whose training lapsed has a Unit Adult's access only.
        lapsed = YouthProtection.Lapsed(type, expiresOn),
        appliesToType = (type & YouthProtection.LeaderTypes) != 0,
        source = full?.YptSource, updatedAt = full?.YptUpdatedAt,
    };

    public record YptUpdate(DateOnly? ExpiresOn);

    /// <summary>
    /// Sets (or clears, null) when an adult member's Youth Protection Training expires. Youth Protection Officers only.
    /// A registered leader whose training has lapsed has only a Unit Adult's access from their next request.
    /// </summary>
    [HttpPut("{id:int}/ypt")]
    public async Task<IActionResult> UpdateYpt(int id, [FromBody] YptUpdate req)
    {
        if (!IsYpo) return Forbidden("Only a Youth Protection Officer can change Youth Protection Training.");
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
        if (u == null) return NotFound();
        if (u.UserType == UserType.Scout) return Problem400("Youth Protection Training is for adult members.");
        if (req.ExpiresOn is { } d && (d.Year < 1990 || d > YouthProtection.Today.AddYears(5)))
            return Problem400("Enter a valid expiration date.");
        u.YptExpiresOn = req.ExpiresOn;
        u.YptSource = req.ExpiresOn == null ? null : $"Youth Protection Officer {Me.User!.DisplayName}";
        u.YptUpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        await audit.LogAsync("YptChanged", "User", id, $"expiresOn={req.ExpiresOn:yyyy-MM-dd} status={YouthProtection.Status(req.ExpiresOn)}");
        return NoContent();
    }

    /// <summary>No deletion: flags the user deleted, hides them and revokes sessions.</summary>
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        if (!Me.Has(SystemRoles.UserManager)) return Forbidden();
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
        if (u == null) return NotFound();
        if (await SystemManagerGuardAsync(id) is { } blocked) return blocked;
        u.IsDeleted = true; u.DeletedAt = DateTime.UtcNow; u.IsActive = false; u.SecurityStamp = Guid.NewGuid().ToString();
        await db.SaveChangesAsync();
        await audit.LogAsync("UserDeleted", "User", id);
        await RefreshChannels(id);
        return NoContent();
    }

    /// <summary>
    /// Deletes your own account, after confirming who you are (the X-Reauth header from POST /api/auth/reauth; never
    /// while emulating). The account is deactivated and every session signed out; only its email and display name are
    /// kept, so the unit's records (RSVPs, messages, the audit log) still say who it was. Removed: every other profile
    /// detail (phone, address, birth date, gender, member ID, allergies, swim test, rank, den or patrol, primary contact,
    /// time zone, calendar feed, password, two-step verification), linked Google, Microsoft, Apple and Facebook sign-ins, positions,
    /// awards, roles, and guardian and emergency-contact links. The profile photo and every health form are deleted from
    /// storage. The last active System Manager can't delete their account.
    /// </summary>
    [HttpDelete("me")]
    public async Task<IActionResult> DeleteMyAccount([FromServices] Reauth reauth)
    {
        if (Me.EmulatedBy != null) return Forbidden("Stop emulating before deleting an account.");
        if (!reauth.Confirmed(Request))
            return StatusCode(StatusCodes.Status403Forbidden, new { error = "Confirm your identity to delete your account.", reauthRequired = true });
        var id = Me.Id;
        var managers = await db.UserRoleAssignments
            .Where(a => a.Role.Title == SystemRoles.SystemManager && a.User.IsActive && !a.User.IsDeleted)
            .Select(a => a.UserId).Distinct().ToListAsync();
        if (managers.Count == 1 && managers[0] == id)
            return Problem400("You're the unit's only System Manager. Give someone else the System Manager role first, so the unit isn't left without one.");
        var u = await db.Users.FirstAsync(x => x.Id == id);
        var log = HttpContext.RequestServices.GetRequiredService<ILogger<UsersController>>();

        // The photo and health forms: their files are deleted; the document rows are marked deleted with their names cleared.
        var docs = await db.Documents.IgnoreQueryFilters(QueryFilters.AllButTenant)
            .Where(d => d.UserId == id && ((d.DocumentType & DocumentType.Health) != 0 || d.Id == u.PhotoDocumentId || d.Title == "Profile photo"))
            .ToListAsync();
        var paths = docs.Select(d => d.StoragePath).Where(p => p != "").Distinct().ToList();
        foreach (var d in docs)
        {
            d.FileName = "deleted"; d.Title = (d.DocumentType & DocumentType.Insurance) != 0 ? "Insurance card (deleted)" : (d.DocumentType & DocumentType.Health) != 0 ? "Health form (deleted)" : "Profile photo (deleted)";
            if (!d.IsDeleted) db.Documents.Remove(d); // marked deleted
        }
        u.PhotoDocumentId = null; u.HealthDocumentId = null; u.InsuranceDocumentId = null;

        // Everything else on the profile, except the email and display name.
        u.Phone = null; u.PhoneNumber = null; u.Address = null; u.DateOfBirth = null; u.Gender = null; u.ScoutAccountId = null; u.TimeZone = null; u.MemberRecord = null;
        u.YptExpiresOn = null; u.YptSource = null; u.YptUpdatedAt = null;
        u.Allergies = null; u.SwimClassificationId = null; u.SwimClassificationDate = null;
        u.HealthDocumentDate = null; u.HealthFormTypeId = null; u.HealthDocumentType = null;
        u.RankId = null; u.UnitId = null; u.PrimaryContactUserId = null; u.CalendarToken = null; u.SocialProviderId = null;
        u.PasswordHash = null; u.MfaMethod = null; u.TwoFactorEnabled = false;
        u.IsActive = false;
        u.SecurityStamp = Guid.NewGuid().ToString(); // signs out every session
        await db.SaveChangesAsync();

        // Sign-ins, two-step keys and recovery codes, positions, awards, roles and family links: deleted outright.
        await db.UserLogins.Where(l => l.UserId == id).ExecuteDeleteAsync();
        await db.UserTokens.Where(t => t.UserId == id).ExecuteDeleteAsync();
        await db.UserClaims.Where(c => c.UserId == id).ExecuteDeleteAsync();
        await db.UserPositions.IgnoreQueryFilters(QueryFilters.AllButTenant).Where(p => p.UserId == id).ExecuteDeleteAsync();
        await db.UserAwards.IgnoreQueryFilters(QueryFilters.AllButTenant).Where(a => a.UserId == id).ExecuteDeleteAsync();
        await db.UserRoleAssignments.IgnoreQueryFilters(QueryFilters.AllButTenant).Where(r => r.UserId == id).ExecuteDeleteAsync();
        await db.UserRelationships.IgnoreQueryFilters(QueryFilters.AllButTenant).Where(r => r.UserId == id || r.RelatedUserId == id).ExecuteDeleteAsync();

        // The stored files, unless another document still points at the same file.
        var shared = await db.Documents.Where(d => paths.Contains(d.StoragePath)).Select(d => d.StoragePath).ToListAsync();
        var deleted = 0;
        foreach (var path in paths.Except(shared))
        {
            try { await storage.DeleteAsync(path); deleted++; }
            catch (Exception ex) { log.LogWarning(ex, "Couldn't delete file {Path} of a deleted account", path); continue; }
            // The file is gone: its documents no longer point at it.
            foreach (var d in docs.Where(d => d.StoragePath == path)) d.StoragePath = "";
        }
        await db.SaveChangesAsync();
        await audit.LogAsync("AccountDeleted", "User", id, $"by the member; documents={docs.Count} files deleted={deleted}");
        await RefreshChannels(id);
        return NoContent();
    }

    /// <summary>Only a System Manager can deactivate or remove a System Manager, and the last active one can't be.</summary>
    private async Task<IActionResult?> SystemManagerGuardAsync(int userId)
    {
        var managers = await db.UserRoleAssignments
            .Where(a => a.Role.Title == SystemRoles.SystemManager && a.User.IsActive && !a.User.IsDeleted)
            .Select(a => a.UserId).Distinct().ToListAsync();
        if (!managers.Contains(userId)) return null;
        if (!Me.Has(SystemRoles.SystemManager)) return Forbidden("Only a System Manager can deactivate or remove a System Manager.");
        if (managers.Count == 1) return Problem400("There must be at least one active System Manager.");
        return null;
    }

    /// <summary>
    /// After a member changes (type, den/patrol, active, approved, guardians): joins or leaves the channels of the
    /// dens/patrols and member types they're in, then re-checks youth protection in every channel affected.
    /// </summary>
    private async Task RefreshChannels(int userId)
    {
        var (joined, left) = await ChannelGroups.SyncForUserAsync(db, userId);
        foreach (var c in joined)
        {
            await hub.Clients.Group(MessagingHub.UserGroup(userId)).SendAsync("channelAdded", new { channelId = c.Id, c.Name });
            await hub.Clients.Group(MessagingHub.ChannelGroup(c.Id)).SendAsync("membersChanged", new { channelId = c.Id });
        }
        foreach (var c in left)
        {
            await MessagingHub.RemoveUserFromChannelAsync(hub, userId, c.Id);
            await hub.Clients.Group(MessagingHub.ChannelGroup(c.Id)).SendAsync("membersChanged", new { channelId = c.Id });
            if (await ChannelRules.RefreshAsync(db, c))
                await hub.Clients.Group(MessagingHub.ChannelGroup(c.Id)).SendAsync("channelStatus", new { channelId = c.Id, c.IsDisabled });
        }
        foreach (var c in await ChannelRules.RefreshForUserAsync(db, userId))
            await hub.Clients.Group(MessagingHub.ChannelGroup(c.Id)).SendAsync("channelStatus", new { channelId = c.Id, c.IsDisabled });
    }

    /// <summary>
    /// Someone else's sign-in details (username, email, member type, two-step verification, lockout): refused (403) when
    /// that member holds a role the actor doesn't, so a User Manager can't take over a System Manager's, Health Officer's
    /// or Youth Protection Officer's account by changing its email and resetting the password. System Managers may.
    /// Null when allowed.
    /// </summary>
    private async Task<IActionResult?> HigherRoleGuardAsync(int id)
    {
        if (id == Me.Id || Me.Has(SystemRoles.SystemManager)) return null;
        var missing = (await db.UserRoleAssignments.Where(r => r.UserId == id).Select(r => r.Role.Title).ToListAsync())
            .Where(t => !Me.Has(t)).Distinct().OrderBy(t => t).ToList();
        return missing.Count == 0 ? null
            : Forbidden($"This member is a {string.Join(", ", missing)}, a role you don't have. Ask a System Manager to change their sign-in details.");
    }

    /// <summary>
    /// User Managers assign roles; only a System Manager can grant or remove System Manager, Health Officer (opens every
    /// health form) and Youth Protection Officer (reads every channel), so a User Manager can't give themselves those.
    /// A role can only be granted to the member types it applies to.
    /// </summary>
    [HttpPut("{id:int}/roles")]
    public async Task<IActionResult> SetRoles(int id, [FromBody] List<int>? roleIds)
    {
        if (roleIds == null) return Problem400("Send the list of role ids.");
        var isUm = Me.Has(SystemRoles.UserManager);
        var isSm = Me.Has(SystemRoles.SystemManager);
        if (!isUm && !isSm) return Forbidden();
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id && !u.IsDeleted);
        if (user == null) return NotFound();
        var roles = await db.Roles.ToDictionaryAsync(r => r.Id);
        var wanted = roleIds.Where(roles.ContainsKey).ToHashSet();
        var current = await db.UserRoleAssignments.Where(r => r.UserId == id).ToListAsync();
        var removed = current.Where(r => !wanted.Contains(r.RoleId)).ToList();
        var added = wanted.Where(rid => current.All(c => c.RoleId != rid)).Select(rid => roles[rid]).ToList();
        var changed = removed.Select(r => roles.GetValueOrDefault(r.RoleId)?.Title).Concat(added.Select(r => r.Title)).ToList();

        if (changed.Contains(SystemRoles.SystemManager))
        {
            if (!isSm) return Forbidden("Only a System Manager can grant or remove the System Manager role.");
            if (removed.Any(r => roles.GetValueOrDefault(r.RoleId)?.Title == SystemRoles.SystemManager) && !await db.UserRoleAssignments.AnyAsync(a =>
                    a.UserId != id && a.Role.Title == SystemRoles.SystemManager && a.User.IsActive && !a.User.IsDeleted))
                return Problem400("There must be at least one active System Manager.");
        }
        var reserved = changed.Where(t => t is SystemRoles.HealthOfficer or SystemRoles.YouthProtectionOfficer).Distinct().ToList();
        if (reserved.Count > 0 && !isSm) return Forbidden($"Only a System Manager can grant or remove {string.Join(" or ", reserved)}.");
        if (!isUm && changed.Any(t => t is not (SystemRoles.SystemManager or SystemRoles.HealthOfficer or SystemRoles.YouthProtectionOfficer)))
            return Forbidden();
        var notApplicable = added.Where(r => (r.UserTypes & user.UserType) == UserType.None).Select(r => r.Title).ToList();
        if (notApplicable.Count > 0)
            return Problem400($"{string.Join(", ", notApplicable)} can't be given to a {UserTypeNames.Of(user.UserType)}.");

        foreach (var r in removed) db.UserRoleAssignments.Remove(r); // soft delete
        foreach (var r in added) db.UserRoleAssignments.Add(new UserRoleAssignment { UserId = id, RoleId = r.Id, AssignedByUserId = Me.Id });
        await db.SaveChangesAsync();
        await audit.LogAsync("RolesChanged", "User", id, string.Join(",", wanted));
        return NoContent();
    }

    /// <summary>User Manager: sets a member's unit positions.</summary>
    [HttpPut("{id:int}/positions")]
    public async Task<IActionResult> SetPositions(int id, [FromBody] List<int>? positionIds)
    {
        if (!Me.Has(SystemRoles.UserManager)) return Forbidden();
        if (positionIds == null) return Problem400("Send the list of position ids.");
        if (!await db.Users.AnyAsync(u => u.Id == id && !u.IsDeleted)) return NotFound();
        var current = await db.UserPositions.Where(p => p.UserId == id).ToListAsync();
        foreach (var p in current.Where(p => !positionIds.Contains(p.PositionId))) db.UserPositions.Remove(p);
        foreach (var pid in positionIds.Distinct().Where(pid => current.All(c => c.PositionId != pid)))
            if (await db.Positions.AnyAsync(p => p.Id == pid && p.OrgType == UnitType))
                db.UserPositions.Add(new UserPosition { UserId = id, PositionId = pid });
        await db.SaveChangesAsync();
        return NoContent();
    }

    public record AwardGrant(int AwardId, DateOnly? DateEarned, string? Notes);

    /// <summary>User Manager: gives a member an award (any member type), with an optional date earned and note.</summary>
    [HttpPost("{id:int}/awards")]
    public async Task<IActionResult> AddAward(int id, [FromBody] AwardGrant req)
    {
        if (!Me.Has(SystemRoles.UserManager)) return Forbidden();
        if (!await db.Users.AnyAsync(u => u.Id == id && !u.IsDeleted)) return NotFound();
        if (!await db.Awards.AnyAsync(a => a.Id == req.AwardId)) return Problem400("Choose an award.");
        if (req.DateEarned > DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1))) return Problem400("The date earned can't be in the future.");
        if (req.Notes?.Trim().Length > 500) return Problem400("Notes can be at most 500 characters.");
        var ua = new UserAward { UserId = id, AwardId = req.AwardId, DateEarned = req.DateEarned, AwardedByUserId = Me.Id,
            Notes = string.IsNullOrWhiteSpace(req.Notes) ? null : req.Notes.Trim() };
        db.UserAwards.Add(ua);
        await db.SaveChangesAsync();
        await audit.LogAsync("AwardGiven", "User", id, $"award={req.AwardId}");
        return Ok(new { ua.Id });
    }

    /// <summary>User Manager: removes an award from a member.</summary>
    [HttpDelete("{id:int}/awards/{userAwardId:int}")]
    public async Task<IActionResult> RemoveAward(int id, int userAwardId)
    {
        if (!Me.Has(SystemRoles.UserManager)) return Forbidden();
        var ua = await db.UserAwards.FirstOrDefaultAsync(a => a.Id == userAwardId && a.UserId == id);
        if (ua == null) return NotFound();
        db.UserAwards.Remove(ua); // soft delete
        await db.SaveChangesAsync();
        await audit.LogAsync("AwardRemoved", "User", id, $"award={ua.AwardId}");
        return NoContent();
    }

    public record RelationshipRequest(int RelatedUserId, RelationshipType Type);

    /// <summary>Unanswered requests (hidden from normal queries by the relationship filter).</summary>
    private IQueryable<UserRelationship> PendingRelationships() =>
        db.UserRelationships.IgnoreQueryFilters(QueryFilters.AllButTenant).AsNoTracking().Where(r => !r.IsDeleted && r.ConfirmedAt == null);

    private static string Describe(RelationshipType type, string subject) =>
        type == RelationshipType.Guardian ? $"a guardian of {subject}" : $"an emergency contact for {subject}";

    /// <summary>
    /// Requests a link; the related person (the guardian or emergency contact) must confirm it before it counts.
    /// Guardian links grant access to a scout's health form, so only User Managers request them. Emergency contacts
    /// can be requested by the member, their guardian or a User Manager. Links added by a User Manager, or naming
    /// yourself, count straight away (the person named is told by email).
    /// </summary>
    [HttpPost("{id:int}/relationships")]
    public async Task<IActionResult> AddRelationship(int id, [FromBody] RelationshipRequest req)
    {
        if (req.Type == RelationshipType.Guardian ? !Me.Has(SystemRoles.UserManager) : !await access.CanActForUserAsync(id))
            return Forbidden();
        if (req.RelatedUserId == id) return Problem400("A user can't be related to themselves.");
        var subject = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id && !u.IsDeleted);
        var related = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == req.RelatedUserId && !u.IsDeleted && u.IsActive && u.ApprovedAt != null);
        if (subject == null || related == null) return NotFound();
        if (req.Type == RelationshipType.Guardian && subject.UserType != UserType.Scout)
            return Problem400("Guardians can only be assigned to youth members.");
        var existing = await db.UserRelationships.IgnoreQueryFilters(QueryFilters.AllButTenant)
            .FirstOrDefaultAsync(r => !r.IsDeleted && r.UserId == id && r.RelatedUserId == req.RelatedUserId && r.Type == req.Type);
        var byUserManager = Me.Has(SystemRoles.UserManager);
        if (existing != null)
        {
            // A User Manager adding a link that's still waiting confirms it.
            if (existing.ConfirmedAt == null && byUserManager)
            {
                existing.ConfirmedAt = DateTime.UtcNow;
                await db.SaveChangesAsync();
                await MakePrimaryIfFirstAsync(id, req.RelatedUserId);
                await audit.LogAsync("RelationshipConfirmedByUserManager", "User", id, $"{req.Type} -> {req.RelatedUserId}");
            }
            return Ok(new { existing.Id, pending = existing.ConfirmedAt == null });
        }

        var selfConfirmed = req.RelatedUserId == Me.Id || byUserManager;
        var rel = new UserRelationship
        {
            UserId = id, RelatedUserId = req.RelatedUserId, Type = req.Type, RequestedByUserId = Me.Id,
            ConfirmedAt = selfConfirmed ? DateTime.UtcNow : null,
        };
        db.UserRelationships.Add(rel);
        await db.SaveChangesAsync();
        await audit.LogAsync(selfConfirmed ? "RelationshipAdded" : "RelationshipRequested", "User", id, $"{req.Type} -> {req.RelatedUserId}");
        if (selfConfirmed) await MakePrimaryIfFirstAsync(id, req.RelatedUserId);
        if (byUserManager && req.RelatedUserId != Me.Id)
            notifier.Send([related.Email], "You were added as a family/contact link",
                $"{Me.User!.DisplayName} (User Manager) listed you as {Describe(req.Type, subject.DisplayName)}."
                + (req.Type == RelationshipType.Guardian ? " Guardians can RSVP for the youth member and open their health form." : "")
                + " If that's not right, ask a User Manager to remove it.", "/");
        if (!selfConfirmed)
        {
            var text = $"{Me.User!.DisplayName} asked to list you as {Describe(req.Type, subject.DisplayName)}.";
            await hub.Clients.Group(MessagingHub.UserGroup(related.Id)).SendAsync("relationshipRequested", new { rel.Id, text });
            notifier.Send([related.Email], "Please confirm a family/contact link",
                text + (req.Type == RelationshipType.Guardian ? " Guardians can RSVP for the youth member and open their health form." : "")
                + " Sign in to confirm or decline.", "/");
        }
        return Ok(new { rel.Id, pending = !selfConfirmed });
    }

    /// <summary>Requests waiting for the signed-in member to confirm.</summary>
    [HttpGet("relationship-requests")]
    public async Task<IActionResult> MyRelationshipRequests() =>
        Ok(await PendingRelationships().Where(r => r.RelatedUserId == Me.Id).OrderBy(r => r.CreatedAt)
            .Select(r => new { r.Id, r.Type, r.UserId, name = r.User.DisplayName, r.CreatedAt,
                requestedBy = db.Users.Where(u => u.Id == r.RequestedByUserId).Select(u => u.DisplayName).FirstOrDefault() })
            .ToListAsync());

    /// <summary>Accepts a request to be someone's guardian or emergency contact (only the person named).</summary>
    [HttpPost("relationship-requests/{relId:int}/confirm")]
    public Task<IActionResult> ConfirmRelationship(int relId) => AnswerRelationship(relId, true);

    /// <summary>Declines a request to be someone's guardian or emergency contact.</summary>
    [HttpPost("relationship-requests/{relId:int}/decline")]
    public Task<IActionResult> DeclineRelationship(int relId) => AnswerRelationship(relId, false);

    /// <summary>Only the person being named (the guardian or emergency contact) can answer.</summary>
    private async Task<IActionResult> AnswerRelationship(int relId, bool accept)
    {
        var rel = await db.UserRelationships.IgnoreQueryFilters(QueryFilters.AllButTenant).Include(r => r.User)
            .FirstOrDefaultAsync(r => r.Id == relId && !r.IsDeleted && r.ConfirmedAt == null);
        if (rel == null) return NotFound();
        if (rel.RelatedUserId != Me.Id) return Forbidden("Only the person being named can answer this request.");
        if (accept) rel.ConfirmedAt = DateTime.UtcNow;
        else db.UserRelationships.Remove(rel); // soft delete
        await db.SaveChangesAsync();
        if (accept) await MakePrimaryIfFirstAsync(rel.UserId, rel.RelatedUserId);
        await audit.LogAsync(accept ? "RelationshipConfirmed" : "RelationshipDeclined", "User", rel.UserId, $"{rel.Type} -> {rel.RelatedUserId}");
        var text = $"{Me.User!.DisplayName} {(accept ? "confirmed" : "declined")} being {Describe(rel.Type, rel.User.DisplayName)}.";
        foreach (var uid in new[] { rel.RequestedByUserId, rel.UserId }.OfType<int>().Distinct().Where(u => u != Me.Id))
            await hub.Clients.Group(MessagingHub.UserGroup(uid)).SendAsync("relationshipAnswered", new { rel.Id, accepted = accept, text });
        return NoContent();
    }

    /// <summary>
    /// Removes a link or withdraws a pending request. Guardian links: User Managers. Emergency contacts: the member,
    /// their guardian, a User Manager, or the contact themselves. Whoever made a pending request can withdraw it.
    /// </summary>
    [HttpDelete("{id:int}/relationships/{relId:int}")]
    public async Task<IActionResult> RemoveRelationship(int id, int relId)
    {
        var rel = await db.UserRelationships.IgnoreQueryFilters(QueryFilters.AllButTenant).FirstOrDefaultAsync(r => r.Id == relId && r.UserId == id && !r.IsDeleted);
        if (rel == null) return NotFound();
        var allowed = rel.Type == RelationshipType.Guardian
            ? Me.Has(SystemRoles.UserManager)
            : await access.CanActForUserAsync(id) || rel.RelatedUserId == Me.Id;
        if (!allowed && !(rel.ConfirmedAt == null && rel.RequestedByUserId == Me.Id)) return Forbidden();
        db.UserRelationships.Remove(rel); // soft delete
        await db.SaveChangesAsync();
        await audit.LogAsync(rel.ConfirmedAt == null ? "RelationshipRequestWithdrawn" : "RelationshipRemoved", "User", id, $"{rel.Type} -> {rel.RelatedUserId}");
        // A youth member's chats may have counted on this guardian (youth protection).
        if (rel.Type == RelationshipType.Guardian && rel.ConfirmedAt != null) await RefreshChannels(id);
        return NoContent();
    }

    /// <summary>Uploads a profile photo (JPEG, PNG, GIF or WebP): the member, their guardian, or a User Manager.</summary>
    [HttpPost("{id:int}/photo"), RequestSizeLimit(20 * 1024 * 1024)]
    public async Task<IActionResult> UploadPhoto(int id, IFormFile file)
    {
        if (!await access.CanActForUserAsync(id)) return Forbidden();
        var (error, ext, type) = await UploadCheck.CheckAsync(file, imagesOnly: true);
        if (error != null) return Problem400(error);
        var u = await db.Users.FirstAsync(x => x.Id == id);
        await using var s = file.OpenReadStream();
        var (path, enc) = await storage.StoreAsync(s, file.FileName, type);
        var doc = new Document
        {
            UserId = id, UploadedByUserId = Me.Id, StoragePath = path, IsEncrypted = enc, FileName = Path.GetFileName(file.FileName),
            ContentType = type, Extension = ext, FileSizeBytes = file.Length, Visibility = DocumentVisibility.Private,
            DocumentType = DocumentType.General, Title = "Profile photo", ReplacesDocumentId = u.PhotoDocumentId
        };
        db.Documents.Add(doc);
        await db.SaveChangesAsync();
        if (u.PhotoDocumentId is int old)
        {
            var prev = await db.Documents.FindAsync(old);
            if (prev != null) prev.ReplacedByDocumentId = doc.Id;
        }
        u.PhotoDocumentId = doc.Id;
        await db.SaveChangesAsync();
        return Ok(new { photoDocumentId = doc.Id });
    }

    /// <summary>
    /// Removes the profile photo (the member, their guardian, or a User Manager): the member shows their highest position's
    /// icon, or their initials, instead. The photo's document is flagged deleted, like any removed document.
    /// </summary>
    [HttpDelete("{id:int}/photo")]
    public async Task<IActionResult> RemovePhoto(int id)
    {
        if (!await access.CanActForUserAsync(id)) return Forbidden();
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == id);
        if (u == null) return NotFound();
        if (u.PhotoDocumentId is not int docId) return NoContent();
        u.PhotoDocumentId = null;
        if (await db.Documents.FindAsync(docId) is { } doc) db.Documents.Remove(doc);
        await db.SaveChangesAsync();
        await audit.LogAsync("PhotoRemoved", "User", id);
        return NoContent();
    }

    // ───────────── Health document (HIPAA) ─────────────

    /// <summary>
    /// Uploads a health form (PDF or image): the member, their guardian, a Health Officer or a User Manager. Uploading
    /// never grants viewing. The uploader must authorize storing the form electronically (storageAuthorized=true); the
    /// authorization is recorded in the audit log.
    /// </summary>
    [HttpPost("{id:int}/health-document"), RequestSizeLimit(50 * 1024 * 1024)]
    public async Task<IActionResult> UploadHealth(int id, IFormFile file, [FromForm] DateOnly completedOn, [FromForm] int? typeId = null,
        [FromForm] bool storageAuthorized = false)
    {
        if (!await access.CanUploadHealthForAsync(id)) return Forbidden();
        if (!branding.Current.HealthUploadsEnabled)
            return Problem400("This unit doesn't collect health form files. Record the form type and the date it was completed instead.");
        if (await CheckHealthFormTypeAsync(typeId) is { } typeError) return Problem400(typeError);
        if (!storageAuthorized) return Problem400("Confirm that you authorize the electronic storage of this health form.");
        if (completedOn > DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1))) return Problem400("Completion date can't be in the future.");
        var (error, ext, mime) = await UploadCheck.CheckAsync(file);
        if (error != null) return Problem400(error);
        if (!FileTypes.IsPreviewable(mime)) return Problem400("Upload the health form as a PDF or a photo (JPEG, PNG).");
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
        if (u == null) return NotFound();
        await using var s = file.OpenReadStream();
        var (path, enc) = await storage.StoreAsync(s, file.FileName, mime);
        var doc = new Document
        {
            UserId = id, UploadedByUserId = Me.Id, StoragePath = path, IsEncrypted = enc,
            FileName = Path.GetFileName(file.FileName), ContentType = mime, Extension = ext, FileSizeBytes = file.Length,
            Visibility = DocumentVisibility.Private, DocumentType = DocumentType.Health, Title = "Health form",
            CompletedOn = completedOn, HealthFormTypeId = typeId, ReplacesDocumentId = u.HealthDocumentId
        };
        db.Documents.Add(doc);
        await db.SaveChangesAsync();
        if (u.HealthDocumentId is int old)
        {
            var prev = await db.Documents.FindAsync(old);
            if (prev != null) prev.ReplacedByDocumentId = doc.Id;
        }
        u.HealthDocumentId = doc.Id; u.HealthDocumentDate = completedOn; u.HealthFormTypeId = typeId;
        await db.SaveChangesAsync();
        await audit.LogAsync("HealthDocumentUploaded", "User", id,
            $"document={doc.Id}; electronic storage authorized by {Me.User!.DisplayName} (user {Me.Id})");
        return Ok(new { documentId = doc.Id, u.HealthDocumentDate, u.HealthFormTypeId });
    }

    /// <summary>
    /// Null when the health form type is fine: one of the unit's current types, or none when the unit has no types.
    /// </summary>
    private async Task<string?> CheckHealthFormTypeAsync(int? typeId)
    {
        if (typeId is int t) return await db.HealthFormTypes.AnyAsync(h => h.Id == t && h.OrgType == UnitType) ? null : "Choose the form type.";
        return await db.HealthFormTypes.AnyAsync(h => h.OrgType == UnitType) ? "Choose the form type." : null;
    }

    /// <summary>The date the form was completed and, optionally, which of the unit's health forms it is (TypeId).</summary>
    public record HealthDateRequest(DateOnly CompletedOn, int? TypeId = null);

    /// <summary>
    /// Sets the health form's type and the date it was completed, without uploading a new form (for example when the form
    /// on file was renewed). The same people as uploading: the member, their guardian, a Health Officer or a User Manager.
    /// </summary>
    [HttpPut("{id:int}/health-date")]
    public async Task<IActionResult> SetHealthDate(int id, [FromBody] HealthDateRequest req)
    {
        if (!await access.CanUploadHealthForAsync(id)) return Forbidden();
        if (req.CompletedOn > DateOnly.FromDateTime(DateTime.UtcNow.AddDays(1))) return Problem400("Completion date can't be in the future.");
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
        if (u == null) return NotFound();
        if (req.TypeId is int t && await CheckHealthFormTypeAsync(t) is { } typeError) return Problem400(typeError);
        var before = $"{u.HealthFormTypeId?.ToString() ?? "none"} {u.HealthDocumentDate?.ToString("yyyy-MM-dd") ?? "none"}";
        u.HealthDocumentDate = req.CompletedOn;
        if (req.TypeId is int type) u.HealthFormTypeId = type;
        if (u.HealthDocumentId is int docId && await db.Documents.FindAsync(docId) is { } doc)
        {
            doc.CompletedOn = req.CompletedOn;
            if (req.TypeId is int dt) doc.HealthFormTypeId = dt;
        }
        await db.SaveChangesAsync();
        await audit.LogAsync("HealthDateUpdated", "User", id, $"type {before} -> {u.HealthFormTypeId?.ToString() ?? "none"} {req.CompletedOn:yyyy-MM-dd}");
        return Ok(new { u.HealthDocumentDate, u.HealthFormTypeId });
    }

    /// <summary>
    /// Removes the member's health form: the files are deleted from storage (the current form and earlier versions it
    /// replaced) and their records are marked deleted. The form type and date completed stay (a paper copy may still be
    /// given to leaders). The same people as uploading: the member, their guardian, a Health Officer or a User Manager.
    /// </summary>
    [HttpDelete("{id:int}/health-document")]
    public async Task<IActionResult> RemoveHealth(int id)
    {
        if (!await access.CanUploadHealthForAsync(id)) return Forbidden();
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
        if (u == null) return NotFound();
        if (u.HealthDocumentId == null) return Problem400("There's no health form on file.");
        var docs = await db.Documents.Where(d => d.UserId == id && (d.DocumentType & DocumentType.Health) != 0 && (d.DocumentType & DocumentType.Insurance) == 0).ToListAsync();
        var paths = docs.Select(d => d.StoragePath).Where(p => p != "").Distinct().ToList();
        db.Documents.RemoveRange(docs); // marked deleted
        u.HealthDocumentId = null;
        await db.SaveChangesAsync();
        // The files go too, unless another document still points at the same stored file.
        var shared = await db.Documents.Where(d => paths.Contains(d.StoragePath)).Select(d => d.StoragePath).ToListAsync();
        var deleted = 0;
        foreach (var path in paths.Except(shared))
        {
            try { await storage.DeleteAsync(path); deleted++; }
            catch (Exception ex) { HttpContext.RequestServices.GetRequiredService<ILogger<UsersController>>().LogWarning(ex, "Couldn't delete health form file {Path}", path); }
        }
        await audit.LogAsync("HealthDocumentRemoved", "User", id, $"documents={string.Join(",", docs.Select(d => d.Id))} files deleted={deleted}");
        return NoContent();
    }

    /// <summary>
    /// Downloads a health form under the HIPAA rules. Every view and denial is audited. Needs a current identity
    /// confirmation (X-Reauth header from POST /api/auth/reauth); never while emulating.
    /// </summary>
    [HttpGet("{id:int}/health-document")]
    public async Task<IActionResult> DownloadHealth(int id, [FromServices] Reauth reauth)
    {
        var docId = await db.Users.Where(u => u.Id == id).Select(u => u.HealthDocumentId).FirstOrDefaultAsync();
        if (docId == null) return NotFound();
        if (!await access.CanViewHealthAsync(id))
        {
            await audit.LogAsync("HealthDocumentDenied", "User", id);
            return Forbidden();
        }
        if (reauth.Check(Request) is { } refused) return refused;
        var doc = await db.Documents.FirstAsync(d => d.Id == docId);
        await audit.LogAsync("HealthDocumentViewed", "User", id, $"document={doc.Id}");
        Response.Headers.CacheControl = "no-store";
        return File(await storage.OpenAsync(doc.StoragePath, doc.IsEncrypted), doc.ContentType, doc.FileName);
    }

    // ───────────── Insurance card (HIPAA, like the health form) ─────────────

    /// <summary>
    /// Uploads a health insurance card (PDF or photo, both sides in one file when possible): the member, their guardian,
    /// a Health Officer or a User Manager. Stored encrypted, under the health form rules; replaces the card on file.
    /// The uploader must authorize storing it electronically (storageAuthorized=true).
    /// </summary>
    [HttpPost("{id:int}/insurance-card"), RequestSizeLimit(50 * 1024 * 1024)]
    public async Task<IActionResult> UploadInsurance(int id, IFormFile file, [FromForm] bool storageAuthorized = false)
    {
        if (!await access.CanUploadHealthForAsync(id)) return Forbidden();
        if (!branding.Current.HealthUploadsEnabled)
            return Problem400("This unit doesn't collect health files. Give a copy of the insurance card to the unit's leaders.");
        if (!storageAuthorized) return Problem400("Confirm that you authorize the electronic storage of this insurance card.");
        var (error, ext, mime) = await UploadCheck.CheckAsync(file);
        if (error != null) return Problem400(error);
        if (!FileTypes.IsPreviewable(mime)) return Problem400("Upload the insurance card as a PDF or a photo (JPEG, PNG).");
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
        if (u == null) return NotFound();
        await using var s = file.OpenReadStream();
        var (path, enc) = await storage.StoreAsync(s, file.FileName, mime);
        var doc = new Document
        {
            UserId = id, UploadedByUserId = Me.Id, StoragePath = path, IsEncrypted = enc,
            FileName = Path.GetFileName(file.FileName), ContentType = mime, Extension = ext, FileSizeBytes = file.Length,
            Visibility = DocumentVisibility.Private, DocumentType = DocumentType.Health | DocumentType.Insurance, Title = "Insurance card",
            ReplacesDocumentId = u.InsuranceDocumentId
        };
        db.Documents.Add(doc);
        await db.SaveChangesAsync();
        if (u.InsuranceDocumentId is int old && await db.Documents.FindAsync(old) is { } prev) prev.ReplacedByDocumentId = doc.Id;
        u.InsuranceDocumentId = doc.Id;
        await db.SaveChangesAsync();
        await audit.LogAsync("InsuranceCardUploaded", "User", id,
            $"document={doc.Id}; electronic storage authorized by {Me.User!.DisplayName} (user {Me.Id})");
        return Ok(new { documentId = doc.Id });
    }

    /// <summary>Removes the insurance card: its files (and earlier cards it replaced) are deleted and the records marked deleted.</summary>
    [HttpDelete("{id:int}/insurance-card")]
    public async Task<IActionResult> RemoveInsurance(int id)
    {
        if (!await access.CanUploadHealthForAsync(id)) return Forbidden();
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == id && !x.IsDeleted);
        if (u == null) return NotFound();
        if (u.InsuranceDocumentId == null) return Problem400("There's no insurance card on file.");
        var docs = await db.Documents.Where(d => d.UserId == id && (d.DocumentType & DocumentType.Insurance) != 0).ToListAsync();
        var paths = docs.Select(d => d.StoragePath).Where(p => p != "").Distinct().ToList();
        db.Documents.RemoveRange(docs); // marked deleted
        u.InsuranceDocumentId = null;
        await db.SaveChangesAsync();
        var shared = await db.Documents.Where(d => paths.Contains(d.StoragePath)).Select(d => d.StoragePath).ToListAsync();
        var deleted = 0;
        foreach (var path in paths.Except(shared))
        {
            try { await storage.DeleteAsync(path); deleted++; }
            catch (Exception ex) { HttpContext.RequestServices.GetRequiredService<ILogger<UsersController>>().LogWarning(ex, "Couldn't delete insurance card file {Path}", path); }
        }
        await audit.LogAsync("InsuranceCardRemoved", "User", id, $"documents={string.Join(",", docs.Select(d => d.Id))} files deleted={deleted}");
        return NoContent();
    }

    /// <summary>Downloads the insurance card under the health form rules (audited, needs a current identity confirmation).</summary>
    [HttpGet("{id:int}/insurance-card")]
    public async Task<IActionResult> DownloadInsurance(int id, [FromServices] Reauth reauth)
    {
        var docId = await db.Users.Where(u => u.Id == id).Select(u => u.InsuranceDocumentId).FirstOrDefaultAsync();
        if (docId == null) return NotFound();
        if (!await access.CanViewHealthAsync(id))
        {
            await audit.LogAsync("HealthDocumentDenied", "User", id, "insurance card");
            return Forbidden();
        }
        if (reauth.Check(Request) is { } refused) return refused;
        var doc = await db.Documents.FirstAsync(d => d.Id == docId);
        await audit.LogAsync("HealthDocumentViewed", "User", id, $"insurance card document={doc.Id}");
        Response.Headers.CacheControl = "no-store";
        return File(await storage.OpenAsync(doc.StoragePath, doc.IsEncrypted), doc.ContentType, doc.FileName);
    }
}
