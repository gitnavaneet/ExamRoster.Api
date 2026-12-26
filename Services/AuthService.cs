using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using ExamRosterSystem.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

namespace ExamRosterSystem.Api.Services;

public record LoginRequest(string? Username, string? Password);
public record LoginResult(string Token, DateTime ExpiresAt, string Role, string Name, string Subtitle, int? RefId);

public static class Roles
{
    public const string Admin = "Admin";
    public const string Student = "Student";
    public const string Invigilator = "Invigilator";
}

/// <summary>
/// Role resolution: configured administrator, then Student (username = roll number), then Invigilator (username = email).
/// Passwords for students/invigilators come from Auth:DefaultPassword (demo accounts).
/// </summary>
public class AuthService
{
    private readonly AppDbContext _db;
    private readonly IConfiguration _cfg;
    public AuthService(AppDbContext db, IConfiguration cfg) { _db = db; _cfg = cfg; }

    public static SymmetricSecurityKey SigningKey(IConfiguration cfg) =>
        new(SHA256.HashData(Encoding.UTF8.GetBytes(cfg["Auth:JwtSecret"] ?? "change-me")));

    private static bool Same(string? a, string? b) =>
        a != null && b != null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));

    public static string Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var h = Rfc2898DeriveBytes.Pbkdf2(password, salt, 100_000, HashAlgorithmName.SHA256, 32);
        return Convert.ToBase64String(salt) + "." + Convert.ToBase64String(h);
    }

    private static bool Verify(string password, string stored)
    {
        var p = stored.Split('.');
        if (p.Length != 2) return false;
        var h = Rfc2898DeriveBytes.Pbkdf2(password, Convert.FromBase64String(p[0]), 100_000, HashAlgorithmName.SHA256, 32);
        return CryptographicOperations.FixedTimeEquals(h, Convert.FromBase64String(p[1]));
    }

    /// <summary>Checks a password against the user-chosen credential if one exists, else the configured default.</summary>
    public async Task<bool> PasswordOkAsync(string role, int refId, string pwd)
    {
        var c = await _db.UserCredentials.AsNoTracking().FirstOrDefaultAsync(x => x.Role == role && x.RefId == refId);
        if (c != null) return Verify(pwd, c.PasswordHash);
        return Same(pwd, role == Roles.Admin ? _cfg["Auth:AdminPassword"] : _cfg["Auth:DefaultPassword"]);
    }

    public async Task<LoginResult> LoginAsync(LoginRequest req)
    {
        var user = (req.Username ?? "").Trim();
        var pwd = req.Password ?? "";
        if (user.Length == 0 || pwd.Length == 0) throw new ValidationFailedException("Username and password are required.");

        string role, name, sub; int? refId = null;
        var adminUser = _cfg["Auth:AdminUsername"] ?? "admin";

        if (user.Equals(adminUser, StringComparison.OrdinalIgnoreCase))
        {
            if (!await PasswordOkAsync(Roles.Admin, 0, pwd)) throw Invalid();
            role = Roles.Admin; name = _cfg["Auth:AdminDisplayName"] ?? "Administrator"; sub = "Administrator";
        }
        else if (await _db.Students.AsNoTracking().FirstOrDefaultAsync(s => s.RollNo == user) is { } st)
        {
            if (!await PasswordOkAsync(Roles.Student, st.Id, pwd)) throw Invalid();
            role = Roles.Student; name = st.Name; sub = "Student - " + st.RollNo; refId = st.Id;
        }
        else if (await _db.Invigilators.AsNoTracking().FirstOrDefaultAsync(i => i.Email == user) is { } iv)
        {
            if (!await PasswordOkAsync(Roles.Invigilator, iv.Id, pwd)) throw Invalid();
            role = Roles.Invigilator; name = iv.Name; sub = "Invigilator" + (iv.Department == null ? "" : " - " + iv.Department); refId = iv.Id;
        }
        else throw Invalid();

        var expires = DateTime.UtcNow.AddHours(_cfg.GetValue("Auth:TokenHours", 8));
        var claims = new List<Claim> { new(ClaimTypes.Name, name), new(ClaimTypes.Role, role) };
        if (refId != null) claims.Add(new Claim("refId", refId.Value.ToString()));
        var jwt = new JwtSecurityToken(claims: claims, expires: expires,
            signingCredentials: new SigningCredentials(SigningKey(_cfg), SecurityAlgorithms.HmacSha256));
        return new LoginResult(new JwtSecurityTokenHandler().WriteToken(jwt), expires, role, name, sub, refId);
    }

    private static AppException Invalid() => new UnauthorizedException("Invalid username or password.");
}
