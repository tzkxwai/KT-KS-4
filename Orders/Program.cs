using Microsoft.EntityFrameworkCore;
using System.Net;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddDbContext<Sales>(o => o.UseSqlite("Data Source=orders.db"));
builder.Services.AddHttpClient("gateway", c =>
{
    c.BaseAddress = new Uri("http://127.0.0.1:5100/api/");
    c.Timeout = TimeSpan.FromSeconds(5);
});
var app = builder.Build();
using (var scope = app.Services.CreateScope())
    scope.ServiceProvider.GetRequiredService<Sales>().Database.EnsureCreated();

app.Use(async (context, next) =>
{
    var factory = context.RequestServices.GetRequiredService<IHttpClientFactory>();
    using var client = factory.CreateClient("gateway");
    using var request = new HttpRequestMessage(HttpMethod.Get, "users/me");
    request.Headers.TryAddWithoutValidation("Authorization", context.Request.Headers.Authorization.ToString());
    try
    {
        using var response = await client.SendAsync(request);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            context.Response.StatusCode = 401;
            return;
        }
        response.EnsureSuccessStatusCode();
        var buyer = await response.Content.ReadFromJsonAsync<Buyer>();
        context.Items["buyer"] = buyer!;
        context.Items["gateway"] = client;
        await next(context);
    }
    catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
    {
        if (context.Response.HasStarted) throw;
        context.Response.StatusCode = 503;
    }
});

app.MapGet("/cart", (HttpContext ctx, Sales db) =>
    db.Cart.Where(i => i.UserId == ctx.BuyerId()).Select(i => new { i.ProductId, i.Quantity }).ToList());

app.MapPut("/cart/{id:int}", async (int id, QuantityInput input, HttpContext ctx, Sales db) =>
{
    if (input.Quantity is < 1 or > 99) return Results.BadRequest();
    if (await GetProduct(ctx, id) == null) return Results.NotFound();
    var owner = ctx.BuyerId();
    var item = db.Cart.Find(owner, id);
    if (item == null)
    {
        item = new CartItem { UserId = owner, ProductId = id };
        db.Add(item);
    }
    item.Quantity = input.Quantity;
    await db.SaveChangesAsync();
    return Results.NoContent();
});

app.MapDelete("/cart/{id:int}", (int id, HttpContext ctx, Sales db) =>
{
    if (db.Cart.Find(ctx.BuyerId(), id) is not CartItem item) return Results.NotFound();
    db.Remove(item);
    db.SaveChanges();
    return Results.NoContent();
});

app.MapPost("/orders", async (HttpContext ctx, Sales db) =>
{
    var owner = ctx.BuyerId();
    var items = await db.Cart.Where(i => i.UserId == owner).ToListAsync();
    if (items.Count == 0) return Results.BadRequest("Корзина пуста");
    var buyer = (Buyer)ctx.Items["buyer"]!;
    if (buyer.Address == null || buyer.Name == null) return Results.UnprocessableEntity("Заполните профиль");
    var order = new Order { UserId = owner, Recipient = buyer.Name, Address = buyer.Address };
    foreach (var item in items)
    {
        var product = await GetProduct(ctx, item.ProductId);
        if (product == null) return Results.Conflict(new { item.ProductId });
        order.Lines.Add(new Line(product.Id, product.Name, product.Price, item.Quantity));
    }
    db.Orders.Add(order);
    db.Cart.RemoveRange(items);
    try { await db.SaveChangesAsync(); }
    catch (DbUpdateConcurrencyException) { return Results.Conflict("Корзина изменилась"); }
    return Results.Created($"/api/orders/{order.Id}", order);
});

app.MapGet("/orders", (HttpContext ctx, Sales db) =>
    db.Orders.Where(o => o.UserId == ctx.BuyerId()).OrderByDescending(o => o.Created).ToList());

app.MapGet("/orders/{id:guid}", (Guid id, HttpContext ctx, Sales db) =>
    db.Orders.SingleOrDefault(o => o.UserId == ctx.BuyerId() && o.Id == id) is Order order
        ? Results.Ok(order) : Results.NotFound());
app.Run();

 
static async Task<Product?> GetProduct(HttpContext context, int id)
{
    var client = (HttpClient)context.Items["gateway"]!;
    using var response = await client.GetAsync($"products/{id}");
    if (response.StatusCode == HttpStatusCode.NotFound) return null;
    response.EnsureSuccessStatusCode();
    return await response.Content.ReadFromJsonAsync<Product>();
}

record Buyer(Guid Id, string? Name, string? Address);
record Product(int Id, string Name, decimal Price);
record QuantityInput(int Quantity);

[PrimaryKey(nameof(UserId), nameof(ProductId))]
class CartItem
{
    public Guid UserId { get; set; }
    public int ProductId { get; set; }
    [System.ComponentModel.DataAnnotations.ConcurrencyCheck]
    public int Quantity { get; set; }
}
class Order
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid UserId { get; set; }
    public required string Recipient { get; set; }
    public required string Address { get; set; }
    public DateTime Created { get; set; } = DateTime.UtcNow;
    public List<Line> Lines { get; set; } = [];
    public decimal Total => Lines.Sum(l => l.Price * l.Quantity);
}
record Line(int ProductId, string Name, decimal Price, int Quantity);
class Sales(DbContextOptions<Sales> options) : DbContext(options)
{
    public DbSet<CartItem> Cart => Set<CartItem>();
    public DbSet<Order> Orders => Set<Order>();
    protected override void OnModelCreating(ModelBuilder model) =>
        model.Entity<Order>().OwnsMany(o => o.Lines, lines => lines.ToJson());
}
static class RequestExtensions
{
    public static Guid BuyerId(this HttpContext ctx) => ((Buyer)ctx.Items["buyer"]!).Id;
}
