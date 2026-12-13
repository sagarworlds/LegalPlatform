using System;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Elastic.Clients.Elasticsearch;
using Elastic.Transport;
using MassTransit;
using SearchService.Consumers;
using SearchService.Endpoints;
using SearchService.Infrastructure;
using EventBus;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

var jwtSettings = builder.Configuration.GetSection("JwtSettings");
var secretKey = builder.Configuration.GetRequiredJwtSecret();

builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        ValidIssuer = jwtSettings["Issuer"] ?? "LegalPlatform.Identity",
        ValidAudience = jwtSettings["Audience"] ?? "LegalPlatform.Clients",
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secretKey))
    };
});

builder.Services.AddAuthorization();

// Elasticsearch credentials come from configuration so a deployed environment can point at a
// managed cluster without a rebuild.
var elasticSettings = builder.Configuration.GetSection("Elasticsearch");
var elasticUri = builder.Configuration.GetConnectionString("elasticsearch")
    ?? throw new InvalidOperationException("Missing connection string 'elasticsearch'.");
var settings = new ElasticsearchClientSettings(new Uri(elasticUri))
    .Authentication(new BasicAuthentication(
        elasticSettings["Username"] ?? throw new InvalidOperationException("Missing configuration 'Elasticsearch:Username'."),
        elasticSettings["Password"] ?? throw new InvalidOperationException("Missing configuration 'Elasticsearch:Password'.")));
builder.Services.AddSingleton(new ElasticsearchClient(settings));
builder.Services.AddSingleton<ISearchIndexInitializer, SearchIndexInitializer>();

builder.Services.AddEventBus(builder.Configuration, "search", x =>
{
    x.AddConsumer<WorkflowStepAssignedConsumer>();
    x.AddConsumer<WorkflowCompletedConsumer>();
});

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo { Title = "Search Service API", Version = "v1" });
    
    var securityScheme = new OpenApiSecurityScheme
    {
        Name = "JWT Authentication",
        Description = "Enter JWT Bearer token",
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        Reference = new OpenApiReference
        {
            Id = JwtBearerDefaults.AuthenticationScheme,
            Type = ReferenceType.SecurityScheme
        }
    };
    c.AddSecurityDefinition(securityScheme.Reference.Id, securityScheme);
    c.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        { securityScheme, Array.Empty<string>() }
    });
});

var app = builder.Build();

app.MapDefaultEndpoints();

app.UseAuthentication();
app.UseAuthorization();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

try
{
    var indexInitializer = app.Services.GetRequiredService<ISearchIndexInitializer>();
    await indexInitializer.EnsureIndexAsync(app.Lifetime.ApplicationStopping);
}
catch (Exception ex)
{
    app.Logger.LogWarning(ex, "Elasticsearch index initialization failed during startup; it will retry lazily on demand.");
}

app.MapSearchEndpoints();

app.Run();
