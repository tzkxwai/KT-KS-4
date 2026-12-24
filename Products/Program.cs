using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddDbContext<Catalog>(o => o.UseSqlite("Data Source=products.db"));
var app = builder.Build();
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<Catalog>();
    if (db.Database.EnsureCreated())
    {
        db.Products.AddRange(new Product { Name = "Моти", Price = 160 },
                             new Product { Name = "Лимонад", Price = 120 });
        db.SaveChanges();
    }
}

app.MapGet("/products", (string? q, Catalog db) =>
    db.Products.AsNoTracking().AsEnumerable()
      .Where(p => p.Name.Contains(q?.Trim() ?? "", StringComparison.OrdinalIgnoreCase)).ToList());
app.MapGet("/products/{id:int}", (int id, Catalog db) =>
    db.Products.Find(id) is Product p ? Results.Ok(p) : Results.NotFound());

var admin = app.MapGroup("/products");
admin.AddEndpointFilter(async (context, next) =>
{
    var key = app.Configuration["CATALOG_KEY"];
    if (string.IsNullOrEmpty(key) || context.HttpContext.Request.Headers["X-Catalog-Key"] != key)
        return Results.StatusCode(403);
    return await next(context);
});
admin.MapPost("", (ProductInput data, Catalog db) =>
{
    if (!data.Valid()) return Results.BadRequest();
    var product = new Product { Name = data.Name.Trim(), Price = data.Price };
    db.Add(product);
    db.SaveChanges();
    return Results.Created($"/api/products/{product.Id}", product);
});
admin.MapPut("/{id:int}", (int id, ProductInput data, Catalog db) =>
{
    if (!data.Valid()) return Results.BadRequest();
    if (db.Products.Find(id) is not Product p) return Results.NotFound();
    p.Name = data.Name.Trim();
    p.Price = data.Price;
    db.SaveChanges();
    return Results.Ok(p);
});
admin.MapDelete("/{id:int}", (int id, Catalog db) =>
{
    if (db.Products.Find(id) is not Product p) return Results.NotFound();
    db.Remove(p);
    db.SaveChanges();
    return Results.NoContent();
});
app.Run();

record ProductInput(string Name, decimal Price)
{
    public bool Valid() => !string.IsNullOrWhiteSpace(Name) && Name.Length <= 120
        && Price is > 0 and <= 1000000 && decimal.Round(Price, 2) == Price;
}
class Product
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public decimal Price { get; set; }
}
class Catalog(DbContextOptions<Catalog> options) : DbContext(options)
{
    public DbSet<Product> Products => Set<Product>();
}
