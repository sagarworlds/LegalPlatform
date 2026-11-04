using Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using IdentityService.Domain;
using IdentityService.Endpoints;
using IdentityService.Infrastructure;
using EventBus;
using Auditing;
using ServiceDefaults.Security;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

// PostgreSQL Database integration via Aspire resource connection
builder.AddNpgsqlDbContext<IdentityDbContext>("identity-db");

builder.Services.AddIdentity<ApplicationUser, ApplicationRole>(options =>
{
    options.Password.RequireDigit = false;
    options.Password.RequireLowercase = false;
    options.Password.RequireNonAlphanumeric = false;
    options.Password.RequireUppercase = false;
    options.Password.RequiredLength = 6;
})
    .AddEntityFrameworkStores<IdentityDbContext>()
    .AddDefaultTokenProviders();

// Registered after AddIdentity so bearer authentication, not Identity's cookie scheme, is the default.
// Needed to read the caller's token on /register and to authorize the user administration endpoints.
builder.Services.AddPlatformJwtAuthentication(builder.Configuration);

builder.Services.AddScoped<ITokenService, TokenService>();
builder.Services.AddScoped<IIdentityDataSeeder, IdentityDataSeeder>();

builder.Services.AddEventBus<IdentityDbContext>("IdentityService", builder.Configuration);
builder.Services.AddAuditPublisher("IdentityService");

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

app.MapDefaultEndpoints();

app.UseAuthentication();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

// The schema comes from migrations in every environment. EnsureCreated, used before, created nothing outside Development
// and never changed an existing database.
await app.Services.MigrateDatabaseAsync<IdentityDbContext>();

// Reference data every environment needs: all roles in ServiceDefaults.Security.Roles, and the BootstrapAdmin account only
// when that section is configured (it is in appsettings.Development.json; elsewhere supply BootstrapAdmin__Email and
// BootstrapAdmin__Password for the first start). Idempotent.
using (var seedScope = app.Services.CreateScope())
{
    await seedScope.ServiceProvider.GetRequiredService<IIdentityDataSeeder>().SeedAsync();
}

app.MapIdentityEndpoints();
app.MapUserAdministrationEndpoints();

app.Run();
