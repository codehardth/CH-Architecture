using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Sample;

public static class AppRoutes
{
    public static void Configure(AuthorizationOptions options, bool fallback)
    {
        options.AddPolicy("tenant", p => p.RequireClaim("tenant"));
        options.AddPolicy("read", p => p.RequireClaim("read"));
        options.AddPolicy("write", p => p.RequireClaim("write"));
        options.DefaultPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build();
        if (fallback)
            options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireClaim("fallback").Build();
    }

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapControllers();
        var api = app.MapGroup("/api").RequireAuthorization("tenant");
        var orders = api.MapGroup("/orders").RequireAuthorization("read");
        orders.MapGet("/{id:int}", ReadOrder);
        orders.MapMethods("/batch", ["PUT", "PATCH"], AmendOrders).RequireAuthorization("write");
        orders.MapGet("/status", OrderStatus).AllowAnonymous();
        app.MapGet("/me", CurrentUser).RequireAuthorization();
        app.MapPost("/me", SaveUser).RequireAuthorization("write");
        app.MapGet("/info", Info);
        app.MapGet("/ping", Ping).AllowAnonymous();
    }

    private static string ReadOrder(int id) => "order";
    private static string AmendOrders() => "amended";
    private static string OrderStatus() => "available";
    private static string CurrentUser() => "user";
    private static string SaveUser() => "saved";
    private static string Info() => "info";
    private static string Ping() => "pong";
}

[ApiController]
[Route("api/invoices")]
[Authorize("tenant")]
public sealed class InvoicesController : ControllerBase
{
    [HttpGet("{id:int}")]
    [Authorize("read")]
    public IActionResult ReadInvoice(int id) => Ok();

    [HttpPost]
    [Authorize("write")]
    public IActionResult CreateInvoice() => Ok();

    [HttpGet("status")]
    [AllowAnonymous]
    public IActionResult InvoiceStatus() => Ok();
}

[ApiController]
[Route("api/profile")]
public sealed class ProfileController : ControllerBase
{
    [HttpGet]
    [Authorize]
    public IActionResult Profile() => Ok();

    [HttpGet("info")]
    public IActionResult ProfileInfo() => Ok();
}
