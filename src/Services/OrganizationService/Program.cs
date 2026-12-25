using Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OrganizationService.Endpoints;
using OrganizationService.Infrastructure;
using Auditing;
using EventBus;
using ServiceDefaults.Security;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

// PostgreSQL Database integration via Aspire resource connection
builder.AddNpgsqlDbContext<OrganizationDbContext>("organization-db");

// Validates tokens issued by IdentityService; the endpoints used to be anonymous.
builder.Services.AddPlatformJwtAuthentication(builder.Configuration);

// EventBus for publishing integration events
builder.Services.AddEventBus<OrganizationDbContext>("OrganizationService", builder.Configuration);
builder.Services.AddAuditPublisher("OrganizationService");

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
await app.Services.MigrateDatabaseAsync<OrganizationDbContext>();

app.MapOrganizationEndpoints();

app.Run();
