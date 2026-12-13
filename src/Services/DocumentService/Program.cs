using System;
using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Amazon.S3;
using DocumentService.Endpoints;
using DocumentService.Infrastructure;
using EventBus;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.AddNpgsqlDbContext<DocumentDbContext>("document-db");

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

// S3-compatible object storage. Credentials come from configuration so the same image can
// point at MinIO locally or a hosted S3 bucket without a rebuild.
var storageSettings = builder.Configuration.GetSection("Storage");
var minioEndpoint = builder.Configuration.GetConnectionString("minio")
    ?? throw new InvalidOperationException("Missing connection string 'minio' for the object store.");
var s3Config = new AmazonS3Config
{
    ServiceURL = minioEndpoint,
    ForcePathStyle = true
};
builder.Services.AddSingleton<IAmazonS3>(new AmazonS3Client(
    storageSettings["AccessKey"] ?? throw new InvalidOperationException("Missing configuration 'Storage:AccessKey'."),
    storageSettings["SecretKey"] ?? throw new InvalidOperationException("Missing configuration 'Storage:SecretKey'."),
    s3Config));

builder.Services.AddEventBus(builder.Configuration, "document");

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo { Title = "Document Service API", Version = "v1" });
    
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

// Apply EF Core migrations in every environment.
using (var scope = app.Services.CreateScope())
{
    var dbContext = scope.ServiceProvider.GetRequiredService<DocumentDbContext>();
    await dbContext.Database.MigrateAsync();
}

app.MapDocumentEndpoints();

app.Run();
