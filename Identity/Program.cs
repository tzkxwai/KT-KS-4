using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddDbContext<Accounts>(o => o.UseSqlite("Data Source=identity.db"));
builder.Services.AddScoped<IPasswordHasher<Account>, PasswordHasher<Account>>();
var app = builder.Build();
using (var scope = app.Services.CreateScope())
    scope.ServiceProvider.GetRequiredService<Accounts>().Database.EnsureCreated();

app.MapPost("/users/register", (Credentials input, Accounts db, IPasswordHasher<Account> hasher) =>
{
    if (!input.Valid()) return Results.BadRequest();
    var account = new Account { Email = input.NormalizedEmail() };
    if (db.Users.Any(u => u.Email == account.Email)) return Results.Conflict();
    account.PasswordHash = hasher.HashPassword(account, input.Password);
    db.Add(account);
    try { db.SaveChanges(); }
    catch (DbUpdateException e) when (e.InnerException is Microsoft.Data.Sqlite.SqliteException { SqliteExtendedErrorCode: 2067 })
    {
        return Results.Conflict();
    }
    return Results.Created("/api/users/me", account.Profile());
});

app.MapPost("/users/login", (Credentials input, Accounts db, IPasswordHasher<Account> hasher) =>
{
    if (!input.Valid()) return Results.BadRequest();
    var email = input.NormalizedEmail();
    var user = db.Users.SingleOrDefault(u => u.Email == email);
    if (user == null || hasher.VerifyHashedPassword(user, user.PasswordHash, input.Password)
        == PasswordVerificationResult.Failed) return Results.Unauthorized();

    var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    user.TokenHash = Digest(token);
    user.Expires = DateTime.UtcNow.AddHours(1);
    db.SaveChanges();
    return Results.Ok(new { token, user.Expires });
});

app.MapGet("/users/me", (HttpRequest request, Accounts db) =>
    Current(request, db) is Account user ? Results.Ok(user.Profile()) : Results.Unauthorized());

app.MapPut("/users/me", (ProfileInput data, HttpRequest request, Accounts db) =>
{
    var user = Current(request, db);
    if (user == null) return Results.Unauthorized();
    if (string.IsNullOrWhiteSpace(data.Name) || data.Name.Length > 80 ||
        string.IsNullOrWhiteSpace(data.Address) || data.Address.Length > 250)
        return Results.BadRequest();
    user.Name = data.Name.Trim();
    user.Address = data.Address.Trim();
    db.SaveChanges();
    return Results.Ok(user.Profile());
});

app.MapPost("/users/logout", (HttpRequest request, Accounts db) =>
{
    var user = Current(request, db);
    if (user == null) return Results.Unauthorized();
    user.TokenHash = null;
    db.SaveChanges();
    return Results.NoContent();
});

app.Run();

static string Digest(string token) =>
    Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token)));

static Account? Current(HttpRequest request, Accounts db)
{
    var header = request.Headers.Authorization.ToString();
    if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return null;
    var hash = Digest(header[7..]);
    return db.Users.SingleOrDefault(u => u.TokenHash == hash && u.Expires > DateTime.UtcNow);
}

record ProfileInput(string Name, string Address);
record Credentials(string Email, string Password)
{
    public string NormalizedEmail() => Email.Trim().ToLowerInvariant();
    public bool Valid() => Email is { Length: <= 254 } && new EmailAddressAttribute().IsValid(NormalizedEmail())
        && Password is { Length: >= 8 and <= 128 };
}
[Index(nameof(Email), IsUnique = true)]
class Account
{
    public Guid Id { get; set; }
    public required string Email { get; set; }
    public string PasswordHash { get; set; } = "";
    public string? TokenHash { get; set; }
    public DateTime Expires { get; set; }
    public string? Name { get; set; }
    public string? Address { get; set; }
    public object Profile() => new { Id, Email, Name, Address };
}
class Accounts(DbContextOptions<Accounts> options) : DbContext(options)
{
    public DbSet<Account> Users => Set<Account>();
}
