using Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using UserService.Endpoints;
using UserService.Infrastructure;
using UserService.Consumers;
using Auditing;
using EventBus;
using MassTransit;
using ServiceDefaults.Security;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

// PostgreSQL Database integration via Aspire resource connection
builder.AddNpgsqlDbContext<UserDbContext>("user-db");

// Validates tokens issued by IdentityService; the endpoints used to be anonymous.
builder.Services.AddPlatformJwtAuthentication(builder.Configuration);

// EventBus with registered consumer
builder.Services.AddEventBus<UserDbContext>("UserService", builder.Configuration, cfg =>
{
    cfg.AddConsumer<UserRegisteredConsumer>();
});
builder.Services.AddAuditPublisher("UserService");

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
await app.Services.MigrateDatabaseAsync<UserDbContext>();

app.MapUserEndpoints();

app.Run();
