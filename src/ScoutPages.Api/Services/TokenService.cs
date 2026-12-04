using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.Tokens;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Models;

namespace ScoutPages.Api.Services;

public class TokenService(SymmetricSecurityKey key, AppSettings settings, OrgDirectory orgs)
{
    public const string Issuer = "ScoutPages";
    /// <summary>Claim holding the System Manager's id on an emulation token.</summary>
    public const string EmulatedByClaim = "emu";
    public static readonly TimeSpan EmulationLifetime = TimeSpan.FromMinutes(60);

    /// <param name="user">The member the token signs in.</param>
    /// <param name="emulatedBy">
    /// System Manager acting as <paramref name="user"/> (from the same unit, or from the System Admin unit); such tokens
    /// are short-lived.
    /// </param>
    public string Create(User user, int? emulatedBy = null)
    {
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new("stamp", user.SecurityStamp ?? string.Empty),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            // The account's unit: once signed in, it (not the address) decides which unit's data the requests see.
            new(TenantContext.OrgClaim, user.OrganizationId.ToString()),
            new(TenantContext.OrgSlugClaim, orgs.ById(user.OrganizationId)?.Slug ?? ""),
        };
        if (emulatedBy != null) claims.Add(new Claim(EmulatedByClaim, emulatedBy.Value.ToString()));
        var lifetime = emulatedBy != null ? EmulationLifetime : TimeSpan.FromMinutes(settings.Auth.JwtExpirationMinutes);
        var token = new JwtSecurityToken(Issuer, Issuer, claims,
            expires: DateTime.UtcNow.Add(lifetime),
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    /// <summary>Uses JWT_SECRET, or generates one and keeps it beside the data-protection keys.</summary>
    public static SymmetricSecurityKey LoadKey(string? secret, string keyDir)
    {
        if (string.IsNullOrWhiteSpace(secret))
        {
            Directory.CreateDirectory(keyDir);
            var file = Path.Combine(keyDir, "jwt.key");
            if (!File.Exists(file)) File.WriteAllText(file, Convert.ToBase64String(RandomNumberGenerator.GetBytes(64)));
            secret = File.ReadAllText(file).Trim();
        }
        var bytes = Encoding.UTF8.GetBytes(secret);
        if (bytes.Length < 32) bytes = SHA256.HashData(bytes);
        return new SymmetricSecurityKey(bytes);
    }
}
