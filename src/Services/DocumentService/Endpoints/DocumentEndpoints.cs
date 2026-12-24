using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using DocumentService.Domain;
using DocumentService.Files;
using DocumentService.Infrastructure;
using DocumentService.Models;
using DocumentService.Storage;
using Auditing;
using EventBus.Abstractions;
using Contracts;
using ServiceDefaults.Paging;
using ServiceDefaults.Security;

namespace DocumentService.Endpoints;

public static class DocumentEndpoints
{
    public static IEndpointRouteBuilder MapDocumentEndpoints(this IEndpointRouteBuilder endpoints)
    {
        // Tokens without an organization claim are rejected (403) before any handler runs, as are roles without access to
        // documents. Clients are limited to their own (see DocumentVisibility).
        var group = endpoints.MapGroup("/api/v1/documents").RequireAuthorization(Policies.StaffComplianceAndClients);

        group.MapGet("/", ListDocumentsAsync);
        group.MapPost("/", UploadDocumentAsync).DisableAntiforgery().RequireAuthorization(Policies.StaffAndClients);
        group.MapPost("/{id:guid}/versions", UploadNewVersionAsync).DisableAntiforgery().RequireAuthorization(Policies.StaffAndClients);
        group.MapGet("/{id:guid}/versions", GetDocumentVersionsAsync);
        group.MapGet("/{id:guid}/download", DownloadCurrentVersionAsync);
        group.MapGet("/{id:guid}/versions/{versionId:guid}/download", DownloadSpecificVersionAsync);
        group.MapGet("/{id:guid}/metadata", GetMetadataAsync);

        return endpoints;
    }

    /// <summary>The caller's tenant's documents, newest first, each with its current version only.</summary>
    /// <param name="from">Documents to skip, for paging.</param>
    /// <param name="size">Documents to return (1-100, default 20).</param>
    internal static async Task<IResult> ListDocumentsAsync(
        int? from,
        int? size,
        UserContext user,
        DocumentDbContext dbContext)
    {
        var page = PageRequest.Of(from, size);

        // Id breaks ties so pages stay stable when several documents share a creation time.
        var documents = await dbContext.Documents
            .AsNoTracking()
            .VisibleTo(user)
            .OrderByDescending(d => d.CreatedDate)
            .ThenBy(d => d.Id)
            .Skip(page.From)
            .Take(page.Size)
            .ToListAsync();

        var ids = documents.Select(d => d.Id).ToList();
        var currentVersions = await dbContext.DocumentVersions
            .AsNoTracking()
            .Where(v => v.IsCurrent && ids.Contains(v.DocumentId))
            .ToListAsync();

        return Results.Ok(documents.Select(d =>
            DocumentResponse.From(d, currentVersions.FirstOrDefault(v => v.DocumentId == d.Id))));
    }

    // title/category/changeComment are bound from the multipart body ([FromForm]). Without the attribute, minimal APIs
    // read plain string parameters from the query string, so the portal's multipart upload was rejected with 400.
    internal static async Task<IResult> UploadDocumentAsync(
        UserContext user,
        HttpContext httpContext,
        IFormFile file,
        [FromForm] string title,
        [FromForm] string category,
        DocumentDbContext dbContext,
        IDocumentStorage storage,
        IEventBus eventBus,
        IAuditPublisher audit,
        ILoggerFactory loggerFactory)
    {
        if (UploadRules.Refuse(file) is { } refusal)
        {
            return refusal;
        }

        var fileName = FileNames.Sanitize(file.FileName);
        var fileId = Guid.NewGuid();
        var storagePath = $"{user.TenantId}/{fileId}_{fileName}";

        await using var stream = file.OpenReadStream();
        var sha256Hash = await ComputeSha256HashAsync(stream);
        stream.Position = 0;

        if (await StoreAsync(storage, storagePath, stream, loggerFactory) is { } failure)
        {
            return failure;
        }

        var document = new Document(Guid.NewGuid(), user.TenantId, title, category, user.UserId);
        var version = document.AddVersion(
            fileId, storagePath, fileName, file.Length, ContentTypes.ForFileName(fileName), sha256Hash, user.UserId, "Initial Upload");

        dbContext.Documents.Add(document);

        // Events go to the outbox and are written by the same SaveChanges as the document, so they commit (or fail) together.
        await PublishVersionUploadedAsync(eventBus, user, document, version);
        await audit.PublishAsync(httpContext, AuditEntry.By(user,
            entityType: "Document", entityId: document.Id.ToString(), action: "Upload",
            newValues: $"Title: {document.Title}, File: {version.FileName}"));

        await SaveOrDiscardBlobAsync(dbContext, storage, storagePath, loggerFactory);

        return Results.Ok(new { DocumentId = document.Id, VersionId = version.VersionId, Message = "Document uploaded successfully." });
    }

    internal static async Task<IResult> UploadNewVersionAsync(
        Guid id,
        UserContext user,
        HttpContext httpContext,
        IFormFile file,
        [FromForm] string changeComment,
        DocumentDbContext dbContext,
        IDocumentStorage storage,
        IEventBus eventBus,
        IAuditPublisher audit,
        ILoggerFactory loggerFactory)
    {
        var document = await dbContext.Documents
            .Include(d => d.Versions)
            .VisibleTo(user)
            .FirstOrDefaultAsync(d => d.Id == id);

        if (document == null)
        {
            return Results.NotFound();
        }

        if (UploadRules.Refuse(file) is { } refusal)
        {
            return refusal;
        }

        var fileName = FileNames.Sanitize(file.FileName);
        var fileId = Guid.NewGuid();
        var storagePath = $"{user.TenantId}/{fileId}_{fileName}";

        await using var stream = file.OpenReadStream();
        var sha256Hash = await ComputeSha256HashAsync(stream);
        stream.Position = 0;

        if (await StoreAsync(storage, storagePath, stream, loggerFactory) is { } failure)
        {
            return failure;
        }

        var version = document.AddVersion(
            fileId, storagePath, fileName, file.Length, ContentTypes.ForFileName(fileName), sha256Hash, user.UserId, changeComment ?? string.Empty);

        await PublishVersionUploadedAsync(eventBus, user, document, version);
        await audit.PublishAsync(httpContext, AuditEntry.By(user,
            entityType: "DocumentVersion", entityId: version.VersionId.ToString(), action: "UploadVersion",
            newValues: $"DocumentId: {document.Id}, Version: {version.VersionNumber}, File: {version.FileName}"));

        await SaveOrDiscardBlobAsync(dbContext, storage, storagePath, loggerFactory);

        return Results.Ok(new { DocumentId = document.Id, VersionId = version.VersionId, Message = "New document version uploaded successfully." });
    }

    internal static async Task<IResult> GetDocumentVersionsAsync(
        Guid id,
        UserContext user,
        DocumentDbContext dbContext)
    {
        var versions = await dbContext.DocumentVersions
            .AsNoTracking()
            .VisibleTo(user)
            .Where(v => v.DocumentId == id)
            .OrderByDescending(v => v.VersionNumber)
            .ToListAsync();

        return Results.Ok(versions.Select(DocumentVersionResponse.From));
    }

    internal static async Task<IResult> DownloadCurrentVersionAsync(
        Guid id,
        UserContext user,
        HttpContext httpContext,
        DocumentDbContext dbContext,
        IDocumentStorage storage,
        IAuditPublisher audit,
        ILoggerFactory loggerFactory)
    {
        var version = await dbContext.DocumentVersions
            .AsNoTracking()
            .VisibleTo(user)
            .Where(v => v.DocumentId == id && v.IsCurrent)
            .OrderByDescending(v => v.VersionNumber)
            .FirstOrDefaultAsync();

        if (version == null)
        {
            return Results.NotFound();
        }

        Stream content;
        try
        {
            content = await storage.OpenReadAsync(version.StoragePath);
        }
        catch (DocumentStorageException failure)
        {
            return ContentUnavailable(failure, version, loggerFactory);
        }

        await audit.PublishAsync(httpContext, AuditEntry.By(user,
            entityType: "Document", entityId: id.ToString(), action: "Download",
            newValues: $"FileName: {version.FileName}"));

        // Reading changes no data, but the outbox row holding the audit event only exists once it is saved.
        await dbContext.SaveChangesAsync();

        return FileDownload(httpContext, content, version);
    }

    internal static async Task<IResult> DownloadSpecificVersionAsync(
        Guid id,
        Guid versionId,
        UserContext user,
        HttpContext httpContext,
        DocumentDbContext dbContext,
        IDocumentStorage storage,
        IAuditPublisher audit,
        ILoggerFactory loggerFactory)
    {
        var version = await dbContext.DocumentVersions
            .AsNoTracking()
            .VisibleTo(user)
            .FirstOrDefaultAsync(v => v.VersionId == versionId && v.DocumentId == id);

        if (version == null)
        {
            return Results.NotFound();
        }

        Stream content;
        try
        {
            content = await storage.OpenReadAsync(version.StoragePath);
        }
        catch (DocumentStorageException failure)
        {
            return ContentUnavailable(failure, version, loggerFactory);
        }

        await audit.PublishAsync(httpContext, AuditEntry.By(user,
            entityType: "DocumentVersion", entityId: version.VersionId.ToString(), action: "DownloadVersion",
            newValues: $"DocumentId: {id}, Version: {version.VersionNumber}, FileName: {version.FileName}"));

        // Reading changes no data, but the outbox row holding the audit event only exists once it is saved.
        await dbContext.SaveChangesAsync();

        return FileDownload(httpContext, content, version);
    }

    internal static async Task<IResult> GetMetadataAsync(
        Guid id,
        UserContext user,
        DocumentDbContext dbContext)
    {
        var document = await dbContext.Documents
            .AsNoTracking()
            .VisibleTo(user)
            .Include(d => d.Versions)
            .FirstOrDefaultAsync(d => d.Id == id);

        if (document == null)
        {
            return Results.NotFound();
        }

        return Results.Ok(DocumentResponse.From(document));
    }

    private static Task PublishVersionUploadedAsync(IEventBus eventBus, UserContext user, Document document, DocumentVersion version) =>
        eventBus.PublishAsync(new DocumentVersionUploadedIntegrationEvent
        {
            DocumentId = document.Id,
            VersionId = version.VersionId,
            TenantId = user.TenantId,
            OwnerId = document.OwnerId,
            Title = document.Title,
            Category = document.Category,
            FileName = version.FileName,
            VersionNumber = version.VersionNumber
        });

    /// <summary>
    /// The blob is written before the database row, so a failed save would leave an object nothing references.
    /// On <see cref="DbUpdateException"/> the blob is deleted (best effort, logged if that also fails) and the
    /// original exception is rethrown.
    /// </summary>
    private static async Task SaveOrDiscardBlobAsync(
        DocumentDbContext dbContext,
        IDocumentStorage storage,
        string storagePath,
        ILoggerFactory loggerFactory)
    {
        try
        {
            await dbContext.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            try
            {
                await storage.DeleteAsync(storagePath);
            }
            catch (DocumentStorageException cleanupFailure)
            {
                Logger(loggerFactory).LogError(cleanupFailure, "Saving the document row failed and the uploaded blob {StoragePath} could not be removed; it is orphaned.", storagePath);
            }

            throw;
        }
    }

    /// <summary>Stores the content. Returns null when it is stored, and otherwise the answer explaining why not.</summary>
    private static async Task<IResult?> StoreAsync(IDocumentStorage storage, string storagePath, Stream content, ILoggerFactory loggerFactory)
    {
        try
        {
            await storage.SaveAsync(storagePath, content);
            return null;
        }
        catch (DocumentStorageException failure)
        {
            Logger(loggerFactory).LogError(failure, "Storing {StoragePath} failed.", storagePath);
            return StorageUnavailable();
        }
    }

    private static IResult ContentUnavailable(DocumentStorageException failure, DocumentVersion version, ILoggerFactory loggerFactory)
    {
        Logger(loggerFactory).LogError(failure, "Reading version {VersionId} of document {DocumentId} from {StoragePath} failed.",
            version.VersionId, version.DocumentId, version.StoragePath);

        return failure is DocumentContentMissingException
            ? Results.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "File content missing",
                detail: "The content of this version is no longer in storage. Please tell an administrator.")
            : StorageUnavailable();
    }

    private static IResult StorageUnavailable() => Results.Problem(
        statusCode: StatusCodes.Status503ServiceUnavailable,
        title: "Document storage unavailable",
        detail: "Document storage is not answering. Please try again shortly.");

    private static IResult FileDownload(HttpContext httpContext, Stream content, DocumentVersion version)
    {
        // Name and type are derived again here, so versions saved before uploads were checked are covered too.
        var fileName = FileNames.Sanitize(version.FileName);
        httpContext.Response.Headers.XContentTypeOptions = "nosniff";
        return Results.File(content, ContentTypes.ForFileName(fileName), fileName);
    }

    private static ILogger Logger(ILoggerFactory loggerFactory) => loggerFactory.CreateLogger(typeof(DocumentEndpoints).FullName!);

    private static async Task<string> ComputeSha256HashAsync(Stream stream)
    {
        var hashBytes = await SHA256.HashDataAsync(stream);
        return Convert.ToHexStringLower(hashBytes);
    }
}
