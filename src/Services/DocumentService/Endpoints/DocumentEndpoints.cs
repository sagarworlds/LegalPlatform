using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Amazon.S3;
using Amazon.S3.Model;
using Contracts;
using DocumentService.Domain;
using DocumentService.Infrastructure;
using EventBus.Abstractions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace DocumentService.Endpoints;

public static class DocumentEndpoints
{
    private const string BucketName = "legal-documents";

    public static IEndpointRouteBuilder MapDocumentEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/documents").RequireAuthorization();

        group.MapGet("/", ListDocumentsAsync);
        group.MapPost("/", UploadDocumentAsync).DisableAntiforgery();
        group.MapPost("/{id:guid}/versions", UploadNewVersionAsync).DisableAntiforgery();
        group.MapGet("/{id:guid}/versions", GetDocumentVersionsAsync);
        group.MapGet("/{id:guid}/download", DownloadCurrentVersionAsync);
        group.MapGet("/{id:guid}/versions/{versionId:guid}/download", DownloadSpecificVersionAsync);
        group.MapGet("/{id:guid}/metadata", GetMetadataAsync);

        return endpoints;
    }

    public record DocumentVersionResponse(
        Guid VersionId,
        Guid DocumentId,
        int VersionNumber,
        string FileName,
        long FileSize,
        string MimeType,
        string Sha256Hash,
        Guid CreatedBy,
        DateTime CreatedDate,
        string ChangeComment,
        bool IsCurrent);

    public record DocumentResponse(
        Guid Id,
        Guid TenantId,
        string Title,
        string Category,
        Guid OwnerId,
        DateTime CreatedDate,
        string Status,
        Guid? CurrentVersionId,
        DocumentVersionResponse? CurrentVersion,
        IReadOnlyList<DocumentVersionResponse> Versions);

    private static async Task<IResult> ListDocumentsAsync(
        HttpContext httpContext,
        DocumentDbContext dbContext)
    {
        if (TryGetUserContextOrError(httpContext, out _, out var tenantId) is { } authError)
        {
            return authError;
        }

        var documents = await dbContext.Documents
            .AsNoTracking()
            .Include(d => d.CurrentVersion)
            .Include(d => d.Versions)
            .Where(d => d.TenantId == tenantId)
            .OrderByDescending(d => d.CreatedDate)
            .ToListAsync();

        return Results.Ok(documents.Select(ToDocumentResponse).ToList());
    }

    private static async Task<IResult> UploadDocumentAsync(
        HttpContext httpContext,
        IFormFile? file,
        [FromForm] string? title,
        [FromForm] string? category,
        DocumentDbContext dbContext,
        IAmazonS3 s3Client,
        IEventBus eventBus,
        ILoggerFactory loggerFactory)
    {
        if (TryGetUserContextOrError(httpContext, out var userId, out var tenantId) is { } authError)
        {
            return authError;
        }

        if (!TryValidateFile(file, out var safeFileName, out var contentType, out var fileError))
        {
            return fileError!;
        }

        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(category))
        {
            return Results.BadRequest(new { Message = "Title and category are required." });
        }

        var trimmedTitle = title.Trim();
        var trimmedCategory = category.Trim();
        var logger = loggerFactory.CreateLogger("DocumentService.Endpoints.DocumentEndpoints");

        await EnsureBucketExistsAsync(s3Client);

        using var stream = file!.OpenReadStream();
        var sha256Hash = await ComputeSha256HashAsync(stream);

        var fileId = Guid.NewGuid();
        var storagePath = $"{tenantId}/{fileId}_{safeFileName}";
        stream.Position = 0;

        await s3Client.PutObjectAsync(new PutObjectRequest
        {
            BucketName = BucketName,
            Key = storagePath,
            InputStream = stream,
            ContentType = contentType
        });

        var document = new Document(Guid.NewGuid(), tenantId, trimmedTitle, trimmedCategory, userId);
        var version = new DocumentVersion(
            fileId,
            document.Id,
            versionNumber: 1,
            storagePath: storagePath,
            fileName: safeFileName,
            fileSize: file.Length,
            mimeType: contentType,
            sha256Hash: sha256Hash,
            createdBy: userId,
            changeComment: "Initial Upload"
        );

        document.Versions.Add(version);
        document.CurrentVersionId = version.VersionId;
        document.CurrentVersion = version;

        dbContext.Documents.Add(document);
        try
        {
            await dbContext.SaveChangesAsync();
        }
        catch
        {
            await TryDeleteS3ObjectAsync(s3Client, storagePath, logger);
            throw;
        }

        await PublishAuditLogAsync(
            eventBus,
            httpContext,
            tenantId,
            userId,
            entityType: "Document",
            entityId: document.Id.ToString(),
            action: "Upload",
            newValues: $"Title: {document.Title}, File: {version.FileName}");

        return Results.Ok(new { DocumentId = document.Id, VersionId = version.VersionId, Message = "Document uploaded successfully." });
    }

    private static async Task<IResult> UploadNewVersionAsync(
        Guid id,
        HttpContext httpContext,
        IFormFile? file,
        [FromForm] string? changeComment,
        DocumentDbContext dbContext,
        IAmazonS3 s3Client,
        IEventBus eventBus,
        ILoggerFactory loggerFactory)
    {
        if (TryGetUserContextOrError(httpContext, out var userId, out var tenantId) is { } authError)
        {
            return authError;
        }

        if (!TryValidateFile(file, out var safeFileName, out var contentType, out var fileError))
        {
            return fileError!;
        }

        if (string.IsNullOrWhiteSpace(changeComment))
        {
            return Results.BadRequest(new { Message = "ChangeComment is required." });
        }

        var document = await dbContext.Documents
            .Include(d => d.Versions)
            .FirstOrDefaultAsync(d => d.Id == id && d.TenantId == tenantId);

        if (document == null)
        {
            return Results.NotFound();
        }

        var logger = loggerFactory.CreateLogger("DocumentService.Endpoints.DocumentEndpoints");

        await EnsureBucketExistsAsync(s3Client);

        using var stream = file!.OpenReadStream();
        var sha256Hash = await ComputeSha256HashAsync(stream);

        var fileId = Guid.NewGuid();
        var storagePath = $"{tenantId}/{fileId}_{safeFileName}";
        stream.Position = 0;

        await s3Client.PutObjectAsync(new PutObjectRequest
        {
            BucketName = BucketName,
            Key = storagePath,
            InputStream = stream,
            ContentType = contentType
        });

        foreach (var oldVer in document.Versions)
        {
            oldVer.IsCurrent = false;
        }

        var nextVersionNumber = (document.Versions.Max(v => (int?)v.VersionNumber) ?? 0) + 1;
        var version = new DocumentVersion(
            fileId,
            document.Id,
            versionNumber: nextVersionNumber,
            storagePath: storagePath,
            fileName: safeFileName,
            fileSize: file.Length,
            mimeType: contentType,
            sha256Hash: sha256Hash,
            createdBy: userId,
            changeComment: changeComment.Trim()
        );

        document.Versions.Add(version);
        document.CurrentVersionId = version.VersionId;
        document.CurrentVersion = version;
        document.ConcurrencyStamp = Guid.NewGuid();

        try
        {
            await dbContext.SaveChangesAsync();
        }
        catch (DbUpdateConcurrencyException)
        {
            await TryDeleteS3ObjectAsync(s3Client, storagePath, logger);
            return Results.Conflict(new { Message = "The document was modified concurrently. Please retry." });
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            await TryDeleteS3ObjectAsync(s3Client, storagePath, logger);
            return Results.Conflict(new { Message = "A concurrent version upload conflicted. Please retry." });
        }
        catch
        {
            await TryDeleteS3ObjectAsync(s3Client, storagePath, logger);
            throw;
        }

        await PublishAuditLogAsync(
            eventBus,
            httpContext,
            tenantId,
            userId,
            entityType: "DocumentVersion",
            entityId: version.VersionId.ToString(),
            action: "UploadVersion",
            newValues: $"DocumentId: {document.Id}, Version: {version.VersionNumber}, File: {version.FileName}");

        return Results.Ok(new { DocumentId = document.Id, VersionId = version.VersionId, Message = "New document version uploaded successfully." });
    }

    private static async Task<IResult> GetDocumentVersionsAsync(
        Guid id,
        HttpContext httpContext,
        DocumentDbContext dbContext)
    {
        if (TryGetUserContextOrError(httpContext, out _, out var tenantId) is { } authError)
        {
            return authError;
        }

        var versions = await dbContext.DocumentVersions
            .AsNoTracking()
            .Where(v => v.DocumentId == id && v.Document.TenantId == tenantId)
            .OrderByDescending(v => v.VersionNumber)
            .ToListAsync();

        return Results.Ok(versions.Select(ToVersionResponse).ToList());
    }

    private static async Task<IResult> DownloadCurrentVersionAsync(
        Guid id,
        HttpContext httpContext,
        DocumentDbContext dbContext,
        IAmazonS3 s3Client,
        IEventBus eventBus,
        ILoggerFactory loggerFactory)
    {
        if (TryGetUserContextOrError(httpContext, out var userId, out var tenantId) is { } authError)
        {
            return authError;
        }

        var document = await dbContext.Documents
            .AsNoTracking()
            .Include(d => d.CurrentVersion)
            .FirstOrDefaultAsync(d => d.Id == id && d.TenantId == tenantId);

        if (document == null || document.CurrentVersion == null)
        {
            return Results.NotFound();
        }

        var logger = loggerFactory.CreateLogger("DocumentService.Endpoints.DocumentEndpoints");
        return await StreamDocumentVersionAsync(
            httpContext,
            s3Client,
            eventBus,
            logger,
            tenantId,
            userId,
            entityType: "Document",
            entityId: document.Id.ToString(),
            action: "Download",
            auditNewValues: $"FileName: {document.CurrentVersion.FileName}",
            version: document.CurrentVersion);
    }

    private static async Task<IResult> DownloadSpecificVersionAsync(
        Guid id,
        Guid versionId,
        HttpContext httpContext,
        DocumentDbContext dbContext,
        IAmazonS3 s3Client,
        IEventBus eventBus,
        ILoggerFactory loggerFactory)
    {
        if (TryGetUserContextOrError(httpContext, out var userId, out var tenantId) is { } authError)
        {
            return authError;
        }

        var version = await dbContext.DocumentVersions
            .AsNoTracking()
            .FirstOrDefaultAsync(v => v.VersionId == versionId && v.DocumentId == id && v.Document.TenantId == tenantId);

        if (version == null)
        {
            return Results.NotFound();
        }

        var logger = loggerFactory.CreateLogger("DocumentService.Endpoints.DocumentEndpoints");
        return await StreamDocumentVersionAsync(
            httpContext,
            s3Client,
            eventBus,
            logger,
            tenantId,
            userId,
            entityType: "DocumentVersion",
            entityId: version.VersionId.ToString(),
            action: "DownloadVersion",
            auditNewValues: $"DocumentId: {id}, Version: {version.VersionNumber}, FileName: {version.FileName}",
            version: version);
    }

    private static async Task<IResult> GetMetadataAsync(
        Guid id,
        HttpContext httpContext,
        DocumentDbContext dbContext)
    {
        if (TryGetUserContextOrError(httpContext, out _, out var tenantId) is { } authError)
        {
            return authError;
        }

        var document = await dbContext.Documents
            .AsNoTracking()
            .Include(d => d.CurrentVersion)
            .Include(d => d.Versions)
            .FirstOrDefaultAsync(d => d.Id == id && d.TenantId == tenantId);

        if (document == null)
        {
            return Results.NotFound();
        }

        return Results.Ok(ToDocumentResponse(document));
    }

    private static async Task<IResult> StreamDocumentVersionAsync(
        HttpContext httpContext,
        IAmazonS3 s3Client,
        IEventBus eventBus,
        ILogger logger,
        Guid tenantId,
        Guid userId,
        string entityType,
        string entityId,
        string action,
        string auditNewValues,
        DocumentVersion version)
    {
        var response = await s3Client.GetObjectAsync(BucketName, version.StoragePath);
        httpContext.Response.RegisterForDispose(response);

        try
        {
            await PublishAuditLogAsync(
                eventBus,
                httpContext,
                tenantId,
                userId,
                entityType,
                entityId,
                action,
                auditNewValues);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to publish download audit log for {EntityType} {EntityId}", entityType, entityId);
        }

        var contentType = string.IsNullOrWhiteSpace(version.MIMEType)
            ? "application/octet-stream"
            : version.MIMEType;

        return Results.File(response.ResponseStream, contentType, version.FileName);
    }

    private static IResult? TryGetUserContextOrError(HttpContext httpContext, out Guid userId, out Guid tenantId)
    {
        if (httpContext.TryGetUserContext(out userId, out tenantId))
        {
            return null;
        }

        return httpContext.TryGetUserId(out _) ? Results.Forbid() : Results.Unauthorized();
    }

    private static bool TryValidateFile(IFormFile? file, out string safeFileName, out string contentType, out IResult? errorResult)
    {
        if (file == null || file.Length <= 0)
        {
            safeFileName = string.Empty;
            contentType = string.Empty;
            errorResult = Results.BadRequest(new { Message = "A non-empty file is required." });
            return false;
        }

        var normalizedPath = (file.FileName ?? string.Empty).Replace('\\', '/');
        var candidateName = Path.GetFileName(normalizedPath).Trim();
        if (string.IsNullOrWhiteSpace(candidateName)
            || candidateName is "." or ".."
            || candidateName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            safeFileName = string.Empty;
            contentType = string.Empty;
            errorResult = Results.BadRequest(new { Message = "A valid file name is required." });
            return false;
        }

        safeFileName = candidateName;
        contentType = string.IsNullOrWhiteSpace(file.ContentType) ? "application/octet-stream" : file.ContentType;
        errorResult = null;
        return true;
    }

    private static DocumentResponse ToDocumentResponse(Document document)
    {
        return new DocumentResponse(
            document.Id,
            document.TenantId,
            document.Title,
            document.Category,
            document.OwnerId,
            document.CreatedDate,
            document.Status,
            document.CurrentVersionId,
            document.CurrentVersion == null ? null : ToVersionResponse(document.CurrentVersion),
            document.Versions
                .OrderByDescending(v => v.VersionNumber)
                .Select(ToVersionResponse)
                .ToList());
    }

    private static DocumentVersionResponse ToVersionResponse(DocumentVersion version)
    {
        return new DocumentVersionResponse(
            version.VersionId,
            version.DocumentId,
            version.VersionNumber,
            version.FileName,
            version.FileSize,
            version.MIMEType,
            version.SHA256Hash,
            version.CreatedBy,
            version.CreatedDate,
            version.ChangeComment,
            version.IsCurrent);
    }

    private static Task PublishAuditLogAsync(
        IEventBus eventBus,
        HttpContext httpContext,
        Guid tenantId,
        Guid userId,
        string entityType,
        string entityId,
        string action,
        string newValues)
    {
        return eventBus.PublishAsync(new AuditLogCreatedIntegrationEvent
        {
            TenantId = tenantId,
            UserId = userId,
            ServiceName = "DocumentService",
            EntityType = entityType,
            EntityId = entityId,
            Action = action,
            OldValues = string.Empty,
            NewValues = newValues,
            IPAddress = httpContext.GetClientIpAddress(),
            UserAgent = httpContext.Request.Headers["User-Agent"].ToString() ?? "Unknown",
            CorrelationId = httpContext.TraceIdentifier,
            TraceId = httpContext.TraceIdentifier,
            Outcome = "Success"
        });
    }

    private static async Task TryDeleteS3ObjectAsync(IAmazonS3 s3Client, string storagePath, ILogger logger)
    {
        try
        {
            await s3Client.DeleteObjectAsync(BucketName, storagePath);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to delete orphaned S3 object {StoragePath} after database save failure.", storagePath);
        }
    }

    private static async Task EnsureBucketExistsAsync(IAmazonS3 s3Client)
    {
        var bucketExists = await Amazon.S3.Util.AmazonS3Util.DoesS3BucketExistV2Async(s3Client, BucketName);
        if (!bucketExists)
        {
            try
            {
                await s3Client.PutBucketAsync(BucketName);
            }
            catch (AmazonS3Exception ex) when (ex.ErrorCode is "BucketAlreadyOwnedByYou" or "BucketAlreadyExists")
            {
                // Concurrent bucket creation succeeded in another request.
            }
        }
    }

    private static async Task<string> ComputeSha256HashAsync(Stream stream)
    {
        using var sha256 = SHA256.Create();
        var hashBytes = await sha256.ComputeHashAsync(stream);
        return BitConverter.ToString(hashBytes).Replace("-", "").ToLowerInvariant();
    }
}
