using System.Text;
using CareSlot.Api.Data;
using CareSlot.Api.Domain;
using CareSlot.Api.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddDbContext<CareSlotDbContext>(options =>
    options.UseNpgsql(builder.Configuration.GetConnectionString("CareSlot")));
builder.Services.AddScoped<IBookingStore, EfBookingStore>();
builder.Services.AddScoped<BookingService>();
builder.Services.AddScoped<JwtTokenService>();
builder.Services.AddSingleton(TimeProvider.System);

var jwtKey = builder.Configuration["Jwt:Key"]
    ?? throw new InvalidOperationException("Jwt:Key is not configured. Set Jwt__Key in the environment.");
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"] ?? "CareSlot",
            ValidAudience = builder.Configuration["Jwt:Audience"] ?? "CareSlot",
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
            ClockSkew = TimeSpan.FromMinutes(1),
        };
    });
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("CanView", policy => policy.RequireRole(
        nameof(UserRole.Admin), nameof(UserRole.Receptionist),
        nameof(UserRole.Doctor), nameof(UserRole.Viewer)));
    options.AddPolicy("CanBook", policy => policy.RequireRole(
        nameof(UserRole.Admin), nameof(UserRole.Receptionist)));
    options.AddPolicy("AdminOnly", policy => policy.RequireRole(nameof(UserRole.Admin)));
    // Visit notes are care-record data: Viewer is excluded even from reading.
    options.AddPolicy("CanViewNotes", policy => policy.RequireRole(
        nameof(UserRole.Admin), nameof(UserRole.Receptionist), nameof(UserRole.Doctor)));
    options.AddPolicy("CanWriteNotes", policy => policy.RequireRole(
        nameof(UserRole.Admin), nameof(UserRole.Doctor)));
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

// Exposed for WebApplicationFactory integration tests.
public partial class Program { }
