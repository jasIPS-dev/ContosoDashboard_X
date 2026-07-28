using ContosoDashboard.Models;
using ContosoDashboard.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace ContosoDashboard.Services;

public interface IDocumentService
{
    Task<IReadOnlyList<DocumentUploadResult>> UploadAsync(
        IReadOnlyList<DocumentUploadRequest> requests,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DocumentListItem>> SearchAsync(
        DocumentQuery query,
        CancellationToken cancellationToken = default);

    Task<DocumentContentResult> GetContentAsync(
        int documentId,
        DocumentContentMode mode,
        CancellationToken cancellationToken = default);

    Task<DocumentEditableMetadata?> GetEditableMetadataAsync(
        int documentId,
        CancellationToken cancellationToken = default);

    Task<DocumentOperationResult> UpdateMetadataAsync(
        int documentId,
        DocumentMetadataUpdateRequest request,
        CancellationToken cancellationToken = default);

    Task<DocumentOperationResult> ReplaceFileAsync(
        int documentId,
        DocumentReplaceRequest request,
        CancellationToken cancellationToken = default);

    Task<DocumentOperationResult> DeleteAsync(
        int documentId,
        CancellationToken cancellationToken = default);
}

public sealed class DocumentService : IDocumentService
{
    private readonly ApplicationDbContext _context;
    private readonly IFileStorageService _fileStorage;
    private readonly IMalwareScanService _malwareScanner;
    private readonly IDocumentValidationService _validationService;
    private readonly ICurrentUserContext _currentUserContext;
    private readonly bool _virusScanningEnabled;

    public DocumentService(
        ApplicationDbContext context,
        IFileStorageService fileStorage,
        IMalwareScanService malwareScanner,
        IDocumentValidationService validationService,
        ICurrentUserContext currentUserContext,
        IConfiguration configuration)
    {
        _context = context;
        _fileStorage = fileStorage;
        _malwareScanner = malwareScanner;
        _validationService = validationService;
        _currentUserContext = currentUserContext;
        _virusScanningEnabled = configuration.GetValue<bool>("VirusScanning:Enabled", defaultValue: true);
    }

    public async Task<IReadOnlyList<DocumentUploadResult>> UploadAsync(
        IReadOnlyList<DocumentUploadRequest> requests,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(requests);
        if (requests.Count == 0)
        {
            return [];
        }

        var currentUser = await _currentUserContext.GetCurrentUserAsync();
        if (currentUser is null)
        {
            return requests
                .Select(request => Failure(request, "Authentication is required."))
                .ToArray();
        }

        var projectPermissions = new Dictionary<int, bool>();
        var results = new List<DocumentUploadResult>(requests.Count);
        foreach (var request in requests)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (request.ProjectId is int projectId &&
                !await CanUploadToProjectAsync(projectId, currentUser, projectPermissions, cancellationToken))
            {
                results.Add(Failure(request, "You are not authorized to upload to that project."));
                continue;
            }

            results.Add(await UploadOneAsync(request, currentUser, cancellationToken));
        }

        return results;
    }

    public async Task<IReadOnlyList<DocumentListItem>> SearchAsync(
        DocumentQuery query,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var currentUser = await _currentUserContext.GetCurrentUserAsync();
        if (currentUser is null)
        {
            return [];
        }

        var isAdministrator = string.Equals(
            currentUser.Role,
            UserRole.Administrator.ToString(),
            StringComparison.Ordinal);
        var isTeamLead = string.Equals(
            currentUser.Role,
            UserRole.TeamLead.ToString(),
            StringComparison.Ordinal);
        var department = currentUser.Department;

        var documents = QueryDocumentsViewableBy(currentUser).AsNoTracking();

        documents = query.View switch
        {
            DocumentView.Mine => documents.Where(document => document.UploadedByUserId == currentUser.UserId),
            DocumentView.Project => documents.Where(document => document.ProjectId != null),
            DocumentView.Shared => documents.Where(document => document.Shares.Any(share =>
                share.RecipientUserId == currentUser.UserId ||
                (department != null && share.RecipientDepartment == department))),
            _ => documents.Where(_ => false)
        };

        if (!string.IsNullOrWhiteSpace(query.Category))
        {
            documents = documents.Where(document => document.Category == query.Category);
        }

        if (query.ProjectId is int projectId)
        {
            documents = documents.Where(document => document.ProjectId == projectId);
        }

        if (query.UploadedFromUtc is DateTime uploadedFromUtc)
        {
            documents = documents.Where(document => document.UploadedAtUtc >= uploadedFromUtc);
        }

        if (query.UploadedToUtc is DateTime uploadedToUtc)
        {
            documents = documents.Where(document => document.UploadedAtUtc <= uploadedToUtc);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = $"%{EscapeLikePattern(query.Search.Trim())}%";
            documents = documents.Where(document =>
                EF.Functions.Like(document.Title, pattern, "\\") ||
                (document.Description != null && EF.Functions.Like(document.Description, pattern, "\\")) ||
                document.Tags.Any(tag => EF.Functions.Like(tag.Value, pattern, "\\")) ||
                EF.Functions.Like(document.UploadedByUser.DisplayName, pattern, "\\") ||
                (document.Project != null && EF.Functions.Like(document.Project.Name, pattern, "\\")));
        }

        var orderedDocuments = ApplySort(documents, query.SortBy, query.Direction);
        var maximumResults = Math.Clamp(query.MaximumResults, 1, 500);

        return await orderedDocuments
            .Take(maximumResults)
            .Select(document => new DocumentListItem(
                document.DocumentId,
                document.Title,
                document.Category,
                document.OriginalFileName,
                document.FileSizeBytes,
                document.ContentType,
                document.UploadedAtUtc,
                document.UploadedByUserId,
                document.UploadedByUser.DisplayName,
                document.ProjectId,
                document.Project == null ? null : document.Project.Name,
                isAdministrator ||
                    document.UploadedByUserId == currentUser.UserId ||
                    (isTeamLead && department != null && document.UploadedByUser.Department == department) ||
                    (document.Project != null && document.Project.ProjectManagerId == currentUser.UserId),
                isAdministrator ||
                    document.UploadedByUserId == currentUser.UserId ||
                    (document.Project != null && document.Project.ProjectManagerId == currentUser.UserId),
                isAdministrator ||
                    document.UploadedByUserId == currentUser.UserId ||
                    (document.Project != null && document.Project.ProjectManagerId == currentUser.UserId),
                isAdministrator || document.UploadedByUserId == currentUser.UserId))
            .ToListAsync(cancellationToken);
    }

    public async Task<DocumentContentResult> GetContentAsync(
        int documentId,
        DocumentContentMode mode,
        CancellationToken cancellationToken = default)
    {
        var currentUser = await _currentUserContext.GetCurrentUserAsync();
        if (currentUser is null || documentId <= 0)
        {
            return DocumentContentResult.NotFound();
        }

        var document = await QueryDocumentsViewableBy(currentUser)
            .AsNoTracking()
            .Where(candidate => candidate.DocumentId == documentId)
            .Select(candidate => new
            {
                candidate.DocumentId,
                candidate.Title,
                candidate.OriginalFileName,
                candidate.StorageKey,
                candidate.ContentType,
                candidate.FileSizeBytes,
                candidate.UploadedByUserId
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (document is null)
        {
            return DocumentContentResult.NotFound();
        }

        if (mode == DocumentContentMode.Preview &&
            !DocumentContentResult.PreviewableContentTypes.Contains(document.ContentType))
        {
            return DocumentContentResult.UnsupportedPreviewType();
        }

        var content = await _fileStorage.OpenReadAsync(document.StorageKey, cancellationToken);
        if (content is null)
        {
            return DocumentContentResult.NotFound();
        }

        try
        {
            _context.DocumentActivities.Add(new DocumentActivity
            {
                DocumentId = document.DocumentId,
                DocumentTitleSnapshot = document.Title,
                OriginalFileNameSnapshot = document.OriginalFileName,
                ContentTypeSnapshot = document.ContentType,
                UploaderUserIdSnapshot = document.UploadedByUserId,
                ActorUserId = currentUser.UserId,
                Action = DocumentActivityActions.Download,
                OccurredAtUtc = DateTime.UtcNow
            });
            await _context.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            // Fail closed: content access is only successful when its Download activity is recorded.
            await content.DisposeAsync();
            _context.ChangeTracker.Clear();
            throw;
        }

        return new(
            DocumentContentStatus.Success,
            content,
            document.ContentType,
            document.OriginalFileName,
            document.FileSizeBytes);
    }

    public async Task<DocumentEditableMetadata?> GetEditableMetadataAsync(
        int documentId,
        CancellationToken cancellationToken = default)
    {
        var currentUser = await _currentUserContext.GetCurrentUserAsync();
        if (currentUser is null || documentId <= 0)
        {
            return null;
        }

        return await QueryDocumentsEditableBy(currentUser)
            .AsNoTracking()
            .Where(document => document.DocumentId == documentId)
            .Select(document => new DocumentEditableMetadata(
                document.DocumentId,
                document.Title,
                document.Description,
                document.Category,
                document.Tags.Select(tag => tag.Value).ToList()))
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<DocumentOperationResult> UpdateMetadataAsync(
        int documentId,
        DocumentMetadataUpdateRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var currentUser = await _currentUserContext.GetCurrentUserAsync();
        if (currentUser is null || documentId <= 0)
        {
            return DocumentOperationResult.NotFound();
        }

        var document = await QueryDocumentsEditableBy(currentUser)
            .Include(candidate => candidate.Tags)
            .SingleOrDefaultAsync(candidate => candidate.DocumentId == documentId, cancellationToken);
        if (document is null)
        {
            return DocumentOperationResult.NotFound();
        }

        var validation = _validationService.ValidateMetadata(request);
        if (!validation.IsValid)
        {
            return new(false, string.Join(" ", validation.Errors));
        }

        document.Title = validation.NormalizedTitle!;
        document.Description = validation.NormalizedDescription;
        document.Category = request.Category;
        document.UpdatedAtUtc = DateTime.UtcNow;
        document.Tags.Clear();
        foreach (var tag in validation.NormalizedTags)
        {
            document.Tags.Add(new DocumentTag { Value = tag, NormalizedValue = tag });
        }

        try
        {
            await _context.SaveChangesAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            _context.ChangeTracker.Clear();
            return new(false, "The document could not be updated.");
        }

        return new(true, "Document metadata updated.");
    }

    public async Task<DocumentOperationResult> ReplaceFileAsync(
        int documentId,
        DocumentReplaceRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var currentUser = await _currentUserContext.GetCurrentUserAsync();
        if (currentUser is null || documentId <= 0)
        {
            return DocumentOperationResult.NotFound();
        }

        var document = await QueryDocumentsManageableBy(currentUser)
            .SingleOrDefaultAsync(candidate => candidate.DocumentId == documentId, cancellationToken);
        if (document is null)
        {
            return DocumentOperationResult.NotFound();
        }

        StagedUpload? stagedUpload = null;
        string? promotedStorageKey = null;
        try
        {
            if (request.Content.CanSeek)
            {
                request.Content.Position = 0;
            }

            stagedUpload = await _fileStorage.StageAsync(request.Content, cancellationToken);
            var validation = await _validationService.ValidateAsync(new DocumentUploadRequest
            {
                Content = request.Content,
                OriginalFileName = request.OriginalFileName,
                DeclaredContentType = request.DeclaredContentType,
                FileSizeBytes = request.FileSizeBytes,
                Title = document.Title,
                Description = document.Description,
                Category = document.Category,
                ProjectId = document.ProjectId,
                Tags = []
            }, cancellationToken);
            if (!validation.IsValid)
            {
                return new(false, string.Join(" ", validation.Errors));
            }

            if (_virusScanningEnabled)
            {
                var scanResult = await _malwareScanner.ScanAsync(stagedUpload.FullPath, cancellationToken);
                if (!scanResult.IsClean)
                {
                    return new(false, scanResult.Message);
                }
            }

            promotedStorageKey = await _fileStorage.PromoteAsync(
                stagedUpload,
                document.UploadedByUserId,
                document.ProjectId,
                validation.CanonicalExtension!,
                cancellationToken);

            var previousStorageKey = document.StorageKey;
            document.StorageKey = promotedStorageKey;
            document.OriginalFileName = validation.SafeOriginalFileName!;
            document.ContentType = validation.ValidatedContentType!;
            document.FileExtension = validation.CanonicalExtension!;
            document.FileSizeBytes = request.FileSizeBytes;
            document.UpdatedAtUtc = DateTime.UtcNow;
            await _context.SaveChangesAsync(cancellationToken);

            try
            {
                await _fileStorage.DeleteAsync(previousStorageKey, CancellationToken.None);
            }
            catch
            {
                // The swap already committed; stale-file cleanup logging is added in the hardening phase.
            }

            return new(true, "The document file was replaced.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            _context.ChangeTracker.Clear();
            if (promotedStorageKey is not null)
            {
                try
                {
                    await _fileStorage.DeleteAsync(promotedStorageKey, CancellationToken.None);
                }
                catch
                {
                    // Compensation is best-effort; the previous file and metadata remain authoritative.
                }
            }

            return new(false, "The document file could not be replaced.");
        }
        finally
        {
            if (stagedUpload is not null)
            {
                try
                {
                    await _fileStorage.CleanupAsync(stagedUpload);
                }
                catch
                {
                    // Cleanup is best-effort here and is logged during cross-cutting hardening.
                }
            }
        }
    }

    public async Task<DocumentOperationResult> DeleteAsync(
        int documentId,
        CancellationToken cancellationToken = default)
    {
        var currentUser = await _currentUserContext.GetCurrentUserAsync();
        if (currentUser is null || documentId <= 0)
        {
            return DocumentOperationResult.NotFound();
        }

        var document = await QueryDocumentsManageableBy(currentUser)
            .SingleOrDefaultAsync(candidate => candidate.DocumentId == documentId, cancellationToken);
        if (document is null)
        {
            return DocumentOperationResult.NotFound();
        }

        var stagedDeletion = await _fileStorage.MoveForDeletionAsync(document.StorageKey, cancellationToken);
        try
        {
            _context.DocumentActivities.Add(new DocumentActivity
            {
                DocumentId = document.DocumentId,
                DocumentTitleSnapshot = document.Title,
                OriginalFileNameSnapshot = document.OriginalFileName,
                ContentTypeSnapshot = document.ContentType,
                UploaderUserIdSnapshot = document.UploadedByUserId,
                ActorUserId = currentUser.UserId,
                Action = DocumentActivityActions.Delete,
                OccurredAtUtc = DateTime.UtcNow
            });
            _context.Documents.Remove(document);

            // One SaveChanges = one database transaction: the retained Delete activity and the
            // cascading removal of live metadata commit or roll back together.
            await _context.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            _context.ChangeTracker.Clear();
            if (stagedDeletion is not null)
            {
                try
                {
                    await _fileStorage.RestoreAsync(stagedDeletion, CancellationToken.None);
                }
                catch
                {
                    // Restore failures are surfaced through hardening-phase logging.
                }
            }

            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            return new(false, "The document could not be deleted.");
        }

        if (stagedDeletion is not null)
        {
            try
            {
                await _fileStorage.CleanupAsync(stagedDeletion);
            }
            catch
            {
                // The live document is already gone; leftover staging cleanup is logged later.
            }
        }

        return new(true, "The document was permanently deleted.");
    }

    private IQueryable<Models.Document> QueryDocumentsViewableBy(CurrentUser currentUser)
    {
        var userId = currentUser.UserId;
        var department = currentUser.Department;
        var isAdministrator = HasRole(currentUser, UserRole.Administrator);
        var isTeamLead = HasRole(currentUser, UserRole.TeamLead);

        return _context.Documents.Where(document =>
            isAdministrator ||
            document.UploadedByUserId == userId ||
            (document.ProjectId != null &&
                (document.Project!.ProjectManagerId == userId ||
                 document.Project.ProjectMembers.Any(member => member.UserId == userId))) ||
            document.Shares.Any(share =>
                share.RecipientUserId == userId ||
                (department != null && share.RecipientDepartment == department)) ||
            (isTeamLead && department != null && document.UploadedByUser.Department == department));
    }

    private IQueryable<Models.Document> QueryDocumentsEditableBy(CurrentUser currentUser)
    {
        var userId = currentUser.UserId;
        var department = currentUser.Department;
        var isAdministrator = HasRole(currentUser, UserRole.Administrator);
        var isTeamLead = HasRole(currentUser, UserRole.TeamLead);

        return _context.Documents.Where(document =>
            isAdministrator ||
            document.UploadedByUserId == userId ||
            (isTeamLead && department != null && document.UploadedByUser.Department == department) ||
            (document.ProjectId != null && document.Project!.ProjectManagerId == userId));
    }

    private IQueryable<Models.Document> QueryDocumentsManageableBy(CurrentUser currentUser)
    {
        var userId = currentUser.UserId;
        var isAdministrator = HasRole(currentUser, UserRole.Administrator);

        return _context.Documents.Where(document =>
            isAdministrator ||
            document.UploadedByUserId == userId ||
            (document.ProjectId != null && document.Project!.ProjectManagerId == userId));
    }

    private static bool HasRole(CurrentUser currentUser, UserRole role) =>
        string.Equals(currentUser.Role, role.ToString(), StringComparison.Ordinal);

    private async Task<DocumentUploadResult> UploadOneAsync(
        DocumentUploadRequest request,
        CurrentUser currentUser,
        CancellationToken cancellationToken)
    {
        StagedUpload? stagedUpload = null;
        string? promotedStorageKey = null;

        try
        {
            if (request.Content.CanSeek)
            {
                request.Content.Position = 0;
            }

            stagedUpload = await _fileStorage.StageAsync(request.Content, cancellationToken);
            var validation = await _validationService.ValidateAsync(request, cancellationToken);
            if (!validation.IsValid)
            {
                return Failure(request, string.Join(" ", validation.Errors));
            }

            if (_virusScanningEnabled)
            {
                var scanResult = await _malwareScanner.ScanAsync(stagedUpload.FullPath, cancellationToken);
                if (!scanResult.IsClean)
                {
                    return Failure(request, scanResult.Message);
                }
            }

            promotedStorageKey = await _fileStorage.PromoteAsync(
                stagedUpload,
                currentUser.UserId,
                request.ProjectId,
                validation.CanonicalExtension!,
                cancellationToken);

            var now = DateTime.UtcNow;
            var document = new Models.Document
            {
                Title = validation.NormalizedTitle!,
                Description = validation.NormalizedDescription,
                Category = request.Category,
                OriginalFileName = validation.SafeOriginalFileName!,
                StorageKey = promotedStorageKey,
                FileSizeBytes = request.FileSizeBytes,
                ContentType = validation.ValidatedContentType!,
                FileExtension = validation.CanonicalExtension!,
                UploadedAtUtc = now,
                UpdatedAtUtc = now,
                UploadedByUserId = currentUser.UserId,
                ProjectId = request.ProjectId,
                Tags = validation.NormalizedTags.Select(tag => new DocumentTag
                {
                    Value = tag,
                    NormalizedValue = tag
                }).ToList()
            };

            await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
            try
            {
                _context.Documents.Add(document);
                await _context.SaveChangesAsync(cancellationToken);

                _context.DocumentActivities.Add(new DocumentActivity
                {
                    DocumentId = document.DocumentId,
                    DocumentTitleSnapshot = document.Title,
                    OriginalFileNameSnapshot = document.OriginalFileName,
                    ContentTypeSnapshot = document.ContentType,
                    UploaderUserIdSnapshot = document.UploadedByUserId,
                    ActorUserId = currentUser.UserId,
                    Action = DocumentActivityActions.Upload,
                    OccurredAtUtc = now
                });
                await _context.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch
            {
                await transaction.RollbackAsync(CancellationToken.None);
                _context.ChangeTracker.Clear();
                throw;
            }

            return new(request.OriginalFileName, true, document.DocumentId, "Upload completed.");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            if (promotedStorageKey is not null)
            {
                try
                {
                    await _fileStorage.DeleteAsync(promotedStorageKey, CancellationToken.None);
                }
                catch
                {
                    // The upload still fails closed; operational logging is added in the hardening phase.
                }
            }

            return Failure(request, "The file could not be uploaded.");
        }
        finally
        {
            if (stagedUpload is not null)
            {
                try
                {
                    await _fileStorage.CleanupAsync(stagedUpload);
                }
                catch
                {
                    // Cleanup is best-effort here and is logged during cross-cutting hardening.
                }
            }
        }
    }

    private async Task<bool> CanUploadToProjectAsync(
        int projectId,
        CurrentUser currentUser,
        IDictionary<int, bool> permissionCache,
        CancellationToken cancellationToken)
    {
        if (projectId <= 0)
        {
            return false;
        }

        if (permissionCache.TryGetValue(projectId, out var cachedPermission))
        {
            return cachedPermission;
        }

        var isAdministrator = string.Equals(
            currentUser.Role,
            UserRole.Administrator.ToString(),
            StringComparison.Ordinal);
        var canUpload = isAdministrator || await _context.Projects
            .AsNoTracking()
            .AnyAsync(
                project => project.ProjectId == projectId &&
                    (project.ProjectManagerId == currentUser.UserId ||
                     project.ProjectMembers.Any(member => member.UserId == currentUser.UserId)),
                cancellationToken);

        permissionCache[projectId] = canUpload;
        return canUpload;
    }

    private static IOrderedQueryable<Models.Document> ApplySort(
        IQueryable<Models.Document> documents,
        DocumentSortField sortField,
        SortDirection direction) => (sortField, direction) switch
    {
        (DocumentSortField.Title, SortDirection.Ascending) =>
            documents.OrderBy(document => document.Title).ThenBy(document => document.DocumentId),
        (DocumentSortField.Title, SortDirection.Descending) =>
            documents.OrderByDescending(document => document.Title).ThenBy(document => document.DocumentId),
        (DocumentSortField.Category, SortDirection.Ascending) =>
            documents.OrderBy(document => document.Category).ThenBy(document => document.DocumentId),
        (DocumentSortField.Category, SortDirection.Descending) =>
            documents.OrderByDescending(document => document.Category).ThenBy(document => document.DocumentId),
        (DocumentSortField.FileSize, SortDirection.Ascending) =>
            documents.OrderBy(document => document.FileSizeBytes).ThenBy(document => document.DocumentId),
        (DocumentSortField.FileSize, SortDirection.Descending) =>
            documents.OrderByDescending(document => document.FileSizeBytes).ThenBy(document => document.DocumentId),
        (DocumentSortField.UploadedAt, SortDirection.Ascending) =>
            documents.OrderBy(document => document.UploadedAtUtc).ThenBy(document => document.DocumentId),
        _ => documents.OrderByDescending(document => document.UploadedAtUtc).ThenBy(document => document.DocumentId)
    };

    private static string EscapeLikePattern(string value) => value
        .Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace("%", "\\%", StringComparison.Ordinal)
        .Replace("_", "\\_", StringComparison.Ordinal)
        .Replace("[", "\\[", StringComparison.Ordinal);

    private static DocumentUploadResult Failure(DocumentUploadRequest request, string message) =>
        new(request.OriginalFileName, false, null, message);
}