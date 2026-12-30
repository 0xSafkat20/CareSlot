using CareSlot.Api.Data;
using CareSlot.Api.Domain;
using CareSlot.Api.Services;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddDbContext<CareSlotDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("CareSlot")));
builder.Services.AddScoped<IBookingStore, EfBookingStore>();
builder.Services.AddScoped<BookingService>();
builder.Services.AddSingleton(TimeProvider.System);

// Authentication issuing JWTs is the next milestone; policies already
// describe the intended role split so endpoints are shaped correctly.
builder.Services.AddAuthentication();
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("CanView", policy => policy.RequireRole(
        nameof(UserRole.Admin), nameof(UserRole.Receptionist),
        nameof(UserRole.Doctor), nameof(UserRole.Viewer)));
    options.AddPolicy("CanBook", policy => policy.RequireRole(
        nameof(UserRole.Admin), nameof(UserRole.Receptionist)));
    options.AddPolicy("AdminOnly", policy => policy.RequireRole(nameof(UserRole.Admin)));
});

builder.Services.AddCors(options => options.AddPolicy("frontend", policy =>
    policy.WithOrigins("http://localhost:5173").AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();
app.UseCors("frontend");
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.Run();
