using ContosoDashboard.Models;
using ContosoDashboard.Data;
using Microsoft.EntityFrameworkCore;

namespace ContosoDashboard.Services;

public interface IDocumentService
{
    Task<IReadOnlyList<DocumentUploadResult>> UploadAsync(
        IReadOnlyList<DocumentUploadRequest> requests,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DocumentListItem>> SearchAsync(
        DocumentQuery query,
        CancellationToken cancellationToken = default);
}

public sealed class DocumentService : IDocumentService
{
    private readonly ApplicationDbContext _context;
    private readonly IFileStorageService _fileStorage;
    private readonly IMalwareScanService _malwareScanner;
    private readonly IDocumentValidationService _validationService;
    private readonly ICurrentUserContext _currentUserContext;

    public DocumentService(
        ApplicationDbContext context,
        IFileStorageService fileStorage,
        IMalwareScanService malwareScanner,
        IDocumentValidationService validationService,
        ICurrentUserContext currentUserContext)
    {
        _context = context;
        _fileStorage = fileStorage;
        _malwareScanner = malwareScanner;
        _validationService = validationService;
        _currentUserContext = currentUserContext;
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

        var documents = _context.Documents
            .AsNoTracking()
            .Where(document =>
                isAdministrator ||
                document.UploadedByUserId == currentUser.UserId ||
                (document.ProjectId != null &&
                    (document.Project!.ProjectManagerId == currentUser.UserId ||
                     document.Project.ProjectMembers.Any(member => member.UserId == currentUser.UserId))) ||
                document.Shares.Any(share =>
                    share.RecipientUserId == currentUser.UserId ||
                    (department != null && share.RecipientDepartment == department)) ||
                (isTeamLead && department != null && document.UploadedByUser.Department == department));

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

            var scanResult = await _malwareScanner.ScanAsync(stagedUpload.FullPath, cancellationToken);
            if (!scanResult.IsClean)
            {
                return Failure(request, scanResult.Message);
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