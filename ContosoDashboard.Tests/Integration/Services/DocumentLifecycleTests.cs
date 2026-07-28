using ContosoDashboard.Data;
using ContosoDashboard.Models;
using ContosoDashboard.Services;
using Microsoft.EntityFrameworkCore;

namespace ContosoDashboard.Tests.Integration.Services;

/// <summary>
/// Seeded personas (from ApplicationDbContext.SeedData):
/// 1 = Administrator (IT), 2 = Project Manager of project 1 (Engineering),
/// 3 = Team Lead (Engineering, member of project 1), 4 = Employee owner (Engineering, member of project 1).
/// User 5 (Marketing Employee, no access path) is added per test as an outsider.
/// </summary>
public sealed class DocumentLifecycleTests
{
    private const string NotFoundMessage = "The document was not found.";

    [Fact]
    public async Task UpdateMetadataAsync_OwnerUpdatesMetadataAndReplacesTags()
    {
        await using var fixture = new DocumentDatabaseFixture();
        await fixture.InitializeAsync();
        await using var context = fixture.CreateContext();
        var cancellationToken = TestContext.Current.CancellationToken;
        var document = await SeedDocumentAsync(context, tags: ["OLD"]);
        var service = CreateService(context, userId: 4);

        var result = await service.UpdateMetadataAsync(document.DocumentId, new DocumentMetadataUpdateRequest
        {
            Title = "  Updated Title ",
            Description = "New description",
            Category = DocumentCategories.Presentations,
            Tags = ["fresh", "tags"]
        }, cancellationToken);

        Assert.True(result.Succeeded, result.Message);
        await using var verification = fixture.CreateContext();
        var updated = await verification.Documents
            .Include(d => d.Tags)
            .SingleAsync(d => d.DocumentId == document.DocumentId, cancellationToken);
        Assert.Equal("Updated Title", updated.Title);
        Assert.Equal("New description", updated.Description);
        Assert.Equal(DocumentCategories.Presentations, updated.Category);
        Assert.Equal(["FRESH", "TAGS"], updated.Tags.Select(tag => tag.NormalizedValue).Order().ToArray());
        Assert.True(updated.UpdatedAtUtc > document.UpdatedAtUtc);
        Assert.Equal(document.StorageKey, updated.StorageKey);
    }

    [Fact]
    public async Task UpdateMetadataAsync_RejectsInvalidMetadataWithoutSaving()
    {
        await using var fixture = new DocumentDatabaseFixture();
        await fixture.InitializeAsync();
        await using var context = fixture.CreateContext();
        var document = await SeedDocumentAsync(context);
        var service = CreateService(context, userId: 4);

        var result = await service.UpdateMetadataAsync(document.DocumentId, new DocumentMetadataUpdateRequest
        {
            Title = " ",
            Category = DocumentCategories.Reports
        }, TestContext.Current.CancellationToken);

        Assert.False(result.Succeeded);
        await using var verification = fixture.CreateContext();
        var unchanged = await verification.Documents.SingleAsync(
            d => d.DocumentId == document.DocumentId, TestContext.Current.CancellationToken);
        Assert.Equal(document.Title, unchanged.Title);
    }

    [Fact]
    public async Task TeamLeadInUploaderDepartment_CanEditButCannotReplaceOrDelete()
    {
        await using var fixture = new DocumentDatabaseFixture();
        await fixture.InitializeAsync();
        await using var context = fixture.CreateContext();
        var cancellationToken = TestContext.Current.CancellationToken;
        var document = await SeedDocumentAsync(context);
        var service = CreateService(context, userId: 3, role: UserRole.TeamLead, department: "Engineering");

        var editResult = await service.UpdateMetadataAsync(
            document.DocumentId, ValidMetadataRequest(), cancellationToken);
        var replaceResult = await service.ReplaceFileAsync(
            document.DocumentId, ValidReplaceRequest(), cancellationToken);
        var deleteResult = await service.DeleteAsync(document.DocumentId, cancellationToken);

        Assert.True(editResult.Succeeded, editResult.Message);
        Assert.False(replaceResult.Succeeded);
        Assert.False(deleteResult.Succeeded);
        await using var verification = fixture.CreateContext();
        Assert.True(await verification.Documents.AnyAsync(
            d => d.DocumentId == document.DocumentId, cancellationToken));
    }

    [Fact]
    public async Task ProjectManagerOfManagedProject_CanEditReplaceAndDelete()
    {
        await using var fixture = new DocumentDatabaseFixture();
        await fixture.InitializeAsync();
        await using var context = fixture.CreateContext();
        var cancellationToken = TestContext.Current.CancellationToken;
        var document = await SeedDocumentAsync(context, projectId: 1);
        var service = CreateService(context, userId: 2, role: UserRole.ProjectManager);

        var editResult = await service.UpdateMetadataAsync(
            document.DocumentId, ValidMetadataRequest(), cancellationToken);
        var replaceResult = await service.ReplaceFileAsync(
            document.DocumentId, ValidReplaceRequest(), cancellationToken);
        var deleteResult = await service.DeleteAsync(document.DocumentId, cancellationToken);

        Assert.True(editResult.Succeeded, editResult.Message);
        Assert.True(replaceResult.Succeeded, replaceResult.Message);
        Assert.True(deleteResult.Succeeded, deleteResult.Message);
    }

    [Fact]
    public async Task Administrator_CanEditReplaceAndDeleteAnyDocument()
    {
        await using var fixture = new DocumentDatabaseFixture();
        await fixture.InitializeAsync();
        await using var context = fixture.CreateContext();
        var cancellationToken = TestContext.Current.CancellationToken;
        var document = await SeedDocumentAsync(context);
        var service = CreateService(context, userId: 1, role: UserRole.Administrator, department: "IT");

        var editResult = await service.UpdateMetadataAsync(
            document.DocumentId, ValidMetadataRequest(), cancellationToken);
        var replaceResult = await service.ReplaceFileAsync(
            document.DocumentId, ValidReplaceRequest(), cancellationToken);
        var deleteResult = await service.DeleteAsync(document.DocumentId, cancellationToken);

        Assert.True(editResult.Succeeded, editResult.Message);
        Assert.True(replaceResult.Succeeded, replaceResult.Message);
        Assert.True(deleteResult.Succeeded, deleteResult.Message);
    }

    [Fact]
    public async Task NonOwnerWithoutManagementPath_IsDeniedIndistinguishablyFromMissing()
    {
        await using var fixture = new DocumentDatabaseFixture();
        await fixture.InitializeAsync();
        await using var context = fixture.CreateContext();
        var cancellationToken = TestContext.Current.CancellationToken;
        var document = await SeedDocumentAsync(context);
        var service = CreateService(context, userId: 5, department: "Marketing");

        var editDenied = await service.UpdateMetadataAsync(
            document.DocumentId, ValidMetadataRequest(), cancellationToken);
        var replaceDenied = await service.ReplaceFileAsync(
            document.DocumentId, ValidReplaceRequest(), cancellationToken);
        var deleteDenied = await service.DeleteAsync(document.DocumentId, cancellationToken);
        var editMissing = await service.UpdateMetadataAsync(
            999999, ValidMetadataRequest(), cancellationToken);
        var metadataDenied = await service.GetEditableMetadataAsync(document.DocumentId, cancellationToken);

        Assert.False(editDenied.Succeeded);
        Assert.False(replaceDenied.Succeeded);
        Assert.False(deleteDenied.Succeeded);
        Assert.Equal(editMissing.Message, editDenied.Message);
        Assert.Equal(NotFoundMessage, editDenied.Message);
        Assert.Null(metadataDenied);
        await using var verification = fixture.CreateContext();
        Assert.True(await verification.Documents.AnyAsync(
            d => d.DocumentId == document.DocumentId, cancellationToken));
    }

    [Fact]
    public async Task ReplaceFileAsync_SwapsStorageDeletesPreviousFileAndKeepsIdentity()
    {
        await using var fixture = new DocumentDatabaseFixture();
        await fixture.InitializeAsync();
        await using var context = fixture.CreateContext();
        var cancellationToken = TestContext.Current.CancellationToken;
        var document = await SeedDocumentAsync(context);
        var previousKey = document.StorageKey;
        var storage = new FakeStorage { PromoteKey = "4/personal/replacement.pdf" };
        var service = CreateService(context, userId: 4, storage: storage);

        var result = await service.ReplaceFileAsync(document.DocumentId, new DocumentReplaceRequest
        {
            Content = new MemoryStream("%PDF-replacement"u8.ToArray()),
            OriginalFileName = "updated plan.pdf",
            DeclaredContentType = "application/pdf",
            FileSizeBytes = 16
        }, cancellationToken);

        Assert.True(result.Succeeded, result.Message);
        Assert.Equal(["stage", "validate", "scan", "promote", $"delete:{previousKey}", "cleanup-upload"], storage.OperationsWithValidationAndScan);
        await using var verification = fixture.CreateContext();
        var updated = await verification.Documents.SingleAsync(
            d => d.DocumentId == document.DocumentId, cancellationToken);
        Assert.Equal("4/personal/replacement.pdf", updated.StorageKey);
        Assert.Equal("updated plan.pdf", updated.OriginalFileName);
        Assert.Equal(16, updated.FileSizeBytes);
        Assert.True(updated.UpdatedAtUtc > document.UpdatedAtUtc);
        Assert.Equal(document.Title, updated.Title);
    }

    [Fact]
    public async Task ReplaceFileAsync_DeletesReplacementAndKeepsPreviousFileWhenDatabaseSwapFails()
    {
        await using var fixture = new DocumentDatabaseFixture();
        await fixture.InitializeAsync();
        await using var context = fixture.CreateContext();
        var cancellationToken = TestContext.Current.CancellationToken;
        var document = await SeedDocumentAsync(context);
        var previousKey = document.StorageKey;
        var oversizedKey = $"4/personal/{new string('k', 500)}.pdf";
        var storage = new FakeStorage { PromoteKey = oversizedKey };
        var service = CreateService(context, userId: 4, storage: storage);

        var result = await service.ReplaceFileAsync(
            document.DocumentId, ValidReplaceRequest(), cancellationToken);

        Assert.False(result.Succeeded);
        Assert.Contains($"delete:{oversizedKey}", storage.Operations);
        Assert.DoesNotContain($"delete:{previousKey}", storage.Operations);
        await using var verification = fixture.CreateContext();
        var unchanged = await verification.Documents.SingleAsync(
            d => d.DocumentId == document.DocumentId, cancellationToken);
        Assert.Equal(previousKey, unchanged.StorageKey);
    }

    [Fact]
    public async Task DeleteAsync_RemovesLiveDataAndRetainsAllActivities()
    {
        await using var fixture = new DocumentDatabaseFixture();
        await fixture.InitializeAsync();
        await using var context = fixture.CreateContext();
        var cancellationToken = TestContext.Current.CancellationToken;
        var document = await SeedDocumentAsync(context, tags: ["KEEP"]);
        context.DocumentShares.Add(new DocumentShare
        {
            DocumentId = document.DocumentId,
            RecipientUserId = 3,
            SharedByUserId = 4,
            SharedAtUtc = DateTime.UtcNow
        });
        context.DocumentActivities.Add(new DocumentActivity
        {
            DocumentId = document.DocumentId,
            DocumentTitleSnapshot = document.Title,
            OriginalFileNameSnapshot = document.OriginalFileName,
            ContentTypeSnapshot = document.ContentType,
            UploaderUserIdSnapshot = 4,
            ActorUserId = 4,
            Action = DocumentActivityActions.Upload,
            OccurredAtUtc = DateTime.UtcNow.AddMinutes(-5)
        });
        await context.SaveChangesAsync(cancellationToken);
        var storage = new FakeStorage();
        var service = CreateService(context, userId: 4, storage: storage);

        var result = await service.DeleteAsync(document.DocumentId, cancellationToken);

        Assert.True(result.Succeeded, result.Message);
        Assert.Contains($"move-for-deletion:{document.StorageKey}", storage.Operations);
        Assert.Contains($"cleanup-deletion:{document.StorageKey}", storage.Operations);
        Assert.DoesNotContain($"restore:{document.StorageKey}", storage.Operations);
        await using var verification = fixture.CreateContext();
        Assert.False(await verification.Documents.AnyAsync(
            d => d.DocumentId == document.DocumentId, cancellationToken));
        Assert.False(await verification.DocumentTags.AnyAsync(
            tag => tag.DocumentId == document.DocumentId, cancellationToken));
        Assert.False(await verification.DocumentShares.AnyAsync(
            share => share.DocumentId == document.DocumentId, cancellationToken));
        var activities = await verification.DocumentActivities
            .Where(activity => activity.DocumentId == document.DocumentId)
            .ToListAsync(cancellationToken);
        Assert.Equal(2, activities.Count);
        var deleteActivity = Assert.Single(activities, activity => activity.Action == DocumentActivityActions.Delete);
        Assert.Equal(document.Title, deleteActivity.DocumentTitleSnapshot);
        Assert.Equal(document.ContentType, deleteActivity.ContentTypeSnapshot);
        Assert.Equal(4, deleteActivity.UploaderUserIdSnapshot);
        Assert.Equal(4, deleteActivity.ActorUserId);
        Assert.Single(activities, activity => activity.Action == DocumentActivityActions.Upload);
    }

    [Fact]
    public async Task DeleteAsync_RestoresStagedFileWhenDatabaseDeleteFails()
    {
        await using var fixture = new DocumentDatabaseFixture();
        await fixture.InitializeAsync();
        await using var context = fixture.CreateContext();
        var cancellationToken = TestContext.Current.CancellationToken;
        var document = await SeedDocumentAsync(context);
        var storage = new FakeStorage();
        // Actor 999 has no User row: the Delete activity insert violates its FK and rolls back the transaction.
        var service = CreateService(context, userId: 999, role: UserRole.Administrator, storage: storage);

        var result = await service.DeleteAsync(document.DocumentId, cancellationToken);

        Assert.False(result.Succeeded);
        Assert.Contains($"move-for-deletion:{document.StorageKey}", storage.Operations);
        Assert.Contains($"restore:{document.StorageKey}", storage.Operations);
        Assert.DoesNotContain($"cleanup-deletion:{document.StorageKey}", storage.Operations);
        await using var verification = fixture.CreateContext();
        Assert.True(await verification.Documents.AnyAsync(
            d => d.DocumentId == document.DocumentId, cancellationToken));
        Assert.False(await verification.DocumentActivities.AnyAsync(
            activity => activity.DocumentId == document.DocumentId, cancellationToken));
    }

    [Fact]
    public async Task GetContentAsync_AuthorizedDownload_StreamsContentAndAppendsOneDownloadActivity()
    {
        await using var fixture = new DocumentDatabaseFixture();
        await fixture.InitializeAsync();
        await using var context = fixture.CreateContext();
        var cancellationToken = TestContext.Current.CancellationToken;
        var document = await SeedDocumentAsync(context);
        var storage = new FakeStorage { OpenReadContent = "%PDF-body"u8.ToArray() };
        var service = CreateService(context, userId: 4, storage: storage);

        var result = await service.GetContentAsync(
            document.DocumentId, DocumentContentMode.Download, cancellationToken);

        Assert.Equal(DocumentContentStatus.Success, result.Status);
        Assert.Equal("application/pdf", result.ContentType);
        Assert.Equal(document.OriginalFileName, result.FileName);
        Assert.Equal(document.FileSizeBytes, result.FileSizeBytes);
        using var reader = new MemoryStream();
        await result.Content!.CopyToAsync(reader, cancellationToken);
        Assert.Equal("%PDF-body"u8.ToArray(), reader.ToArray());
        await using var verification = fixture.CreateContext();
        var activity = Assert.Single(await verification.DocumentActivities
            .Where(a => a.DocumentId == document.DocumentId)
            .ToListAsync(cancellationToken));
        Assert.Equal(DocumentActivityActions.Download, activity.Action);
        Assert.Equal(4, activity.ActorUserId);
    }

    [Fact]
    public async Task GetContentAsync_PreviewOfNonPreviewableType_ReturnsUnsupportedWithoutActivity()
    {
        await using var fixture = new DocumentDatabaseFixture();
        await fixture.InitializeAsync();
        await using var context = fixture.CreateContext();
        var cancellationToken = TestContext.Current.CancellationToken;
        var document = await SeedDocumentAsync(
            context,
            contentType: "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            extension: ".docx");
        var storage = new FakeStorage();
        var service = CreateService(context, userId: 4, storage: storage);

        var result = await service.GetContentAsync(
            document.DocumentId, DocumentContentMode.Preview, cancellationToken);

        Assert.Equal(DocumentContentStatus.UnsupportedPreviewType, result.Status);
        Assert.Null(result.Content);
        Assert.DoesNotContain(storage.Operations, operation => operation.StartsWith("open:", StringComparison.Ordinal));
        await using var verification = fixture.CreateContext();
        Assert.False(await verification.DocumentActivities.AnyAsync(
            activity => activity.DocumentId == document.DocumentId, cancellationToken));
    }

    [Fact]
    public async Task GetContentAsync_UnauthorizedOrMissing_ReturnsNotFoundWithoutActivity()
    {
        await using var fixture = new DocumentDatabaseFixture();
        await fixture.InitializeAsync();
        await using var context = fixture.CreateContext();
        var cancellationToken = TestContext.Current.CancellationToken;
        var document = await SeedDocumentAsync(context);
        var service = CreateService(context, userId: 5, department: "Marketing");

        var unauthorized = await service.GetContentAsync(
            document.DocumentId, DocumentContentMode.Download, cancellationToken);
        var missing = await service.GetContentAsync(
            999999, DocumentContentMode.Download, cancellationToken);
        var missingFile = await CreateService(context, userId: 4, storage: new FakeStorage { OpenReadContent = null })
            .GetContentAsync(document.DocumentId, DocumentContentMode.Download, cancellationToken);

        Assert.Equal(DocumentContentStatus.NotFound, unauthorized.Status);
        Assert.Equal(DocumentContentStatus.NotFound, missing.Status);
        Assert.Equal(DocumentContentStatus.NotFound, missingFile.Status);
        await using var verification = fixture.CreateContext();
        Assert.False(await verification.DocumentActivities.AnyAsync(
            activity => activity.DocumentId == document.DocumentId, cancellationToken));
    }

    [Fact]
    public async Task GetEditableMetadataAsync_OwnerReceivesCurrentValues()
    {
        await using var fixture = new DocumentDatabaseFixture();
        await fixture.InitializeAsync();
        await using var context = fixture.CreateContext();
        var document = await SeedDocumentAsync(context, tags: ["ALPHA", "BETA"]);
        var service = CreateService(context, userId: 4);

        var metadata = await service.GetEditableMetadataAsync(
            document.DocumentId, TestContext.Current.CancellationToken);

        Assert.NotNull(metadata);
        Assert.Equal(document.Title, metadata.Title);
        Assert.Equal(document.Category, metadata.Category);
        Assert.Equal(["ALPHA", "BETA"], metadata.Tags.Order().ToArray());
    }

    private static DocumentService CreateService(
        ApplicationDbContext context,
        int userId,
        UserRole role = UserRole.Employee,
        string department = "Engineering",
        FakeStorage? storage = null,
        bool scanIsClean = true)
    {
        storage ??= new FakeStorage();
        return new(
            context,
            storage,
            new FakeScanner(storage.Operations, scanIsClean),
            new FakeValidator(storage.Operations),
            new StubCurrentUserContext(userId, role.ToString(), department));
    }

    private static async Task<Document> SeedDocumentAsync(
        ApplicationDbContext context,
        int ownerUserId = 4,
        int? projectId = null,
        string contentType = "application/pdf",
        string extension = ".pdf",
        params string[] tags)
    {
        var now = DateTime.UtcNow.AddDays(-1);
        var document = new Document
        {
            Title = "Original Title",
            Description = "Original description",
            Category = DocumentCategories.Reports,
            OriginalFileName = $"original{extension}",
            StorageKey = $"{ownerUserId}/{(projectId is int p ? p.ToString() : "personal")}/{Guid.NewGuid():N}{extension}",
            FileSizeBytes = 9,
            ContentType = contentType,
            FileExtension = extension,
            UploadedAtUtc = now,
            UpdatedAtUtc = now,
            UploadedByUserId = ownerUserId,
            ProjectId = projectId,
            Tags = tags.Select(tag => new DocumentTag { Value = tag, NormalizedValue = tag }).ToList()
        };
        context.Documents.Add(document);
        await context.SaveChangesAsync(TestContext.Current.CancellationToken);
        context.ChangeTracker.Clear();
        return document;
    }

    private static DocumentMetadataUpdateRequest ValidMetadataRequest() => new()
    {
        Title = "Edited Title",
        Description = "Edited description",
        Category = DocumentCategories.Reports,
        Tags = ["edited"]
    };

    private static DocumentReplaceRequest ValidReplaceRequest() => new()
    {
        Content = new MemoryStream("%PDF-new"u8.ToArray()),
        OriginalFileName = "replacement.pdf",
        DeclaredContentType = "application/pdf",
        FileSizeBytes = 8
    };

    private sealed class StubCurrentUserContext(int userId, string role, string? department) : ICurrentUserContext
    {
        public Task<CurrentUser?> GetCurrentUserAsync() =>
            Task.FromResult<CurrentUser?>(new(userId, $"User {userId}", role, department));
    }

    private sealed class FakeValidator(List<string> operations) : IDocumentValidationService
    {
        public Task<DocumentValidationResult> ValidateAsync(
            DocumentUploadRequest request,
            CancellationToken cancellationToken = default)
        {
            operations.Add("validate");
            var extension = Path.GetExtension(request.OriginalFileName).ToLowerInvariant();
            return Task.FromResult(new DocumentValidationResult(
                true,
                extension,
                request.DeclaredContentType,
                request.OriginalFileName,
                request.Title.Trim(),
                request.Description,
                request.Tags.Select(tag => tag.Trim().ToUpperInvariant()).ToArray(),
                []));
        }

        public DocumentValidationResult ValidateMetadata(DocumentMetadataUpdateRequest request)
        {
            var title = request.Title.Trim();
            if (title.Length == 0)
            {
                return DocumentValidationResult.Failure("A title between 1 and 255 characters is required.");
            }

            return new(
                true,
                null,
                null,
                null,
                title,
                string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
                request.Tags.Select(tag => tag.Trim().ToUpperInvariant()).ToArray(),
                []);
        }
    }

    private sealed class FakeScanner(List<string> operations, bool isClean) : IMalwareScanService
    {
        public Task<MalwareScanResult> ScanAsync(string filePath, CancellationToken cancellationToken = default)
        {
            operations.Add("scan");
            return Task.FromResult(new MalwareScanResult(
                isClean ? MalwareScanVerdict.Clean : MalwareScanVerdict.ThreatDetected,
                isClean ? "Clean" : "Threat detected"));
        }
    }

    private sealed class FakeStorage : IFileStorageService
    {
        public List<string> Operations { get; } = [];
        public string PromoteKey { get; set; } = "4/personal/promoted.pdf";
        public byte[]? OpenReadContent { get; set; } = "%PDF-body"u8.ToArray();

        /// <summary>Operations including validator/scanner records, for strict ordering assertions.</summary>
        public IReadOnlyList<string> OperationsWithValidationAndScan => Operations;

        public Task<StagedUpload> StageAsync(Stream content, CancellationToken cancellationToken = default)
        {
            Operations.Add("stage");
            return Task.FromResult(new StagedUpload("token", "staged.tmp"));
        }

        public Task<string> PromoteAsync(StagedUpload stagedUpload, int userId, int? projectId, string extension, CancellationToken cancellationToken = default)
        {
            Operations.Add("promote");
            return Task.FromResult(PromoteKey);
        }

        public Task<Stream?> OpenReadAsync(string storageKey, CancellationToken cancellationToken = default)
        {
            Operations.Add($"open:{storageKey}");
            return Task.FromResult<Stream?>(OpenReadContent is null ? null : new MemoryStream(OpenReadContent));
        }

        public Task DeleteAsync(string storageKey, CancellationToken cancellationToken = default)
        {
            Operations.Add($"delete:{storageKey}");
            return Task.CompletedTask;
        }

        public Task<StagedDeletion?> MoveForDeletionAsync(string storageKey, CancellationToken cancellationToken = default)
        {
            Operations.Add($"move-for-deletion:{storageKey}");
            return Task.FromResult<StagedDeletion?>(new(storageKey, "staged.delete"));
        }

        public Task RestoreAsync(StagedDeletion stagedDeletion, CancellationToken cancellationToken = default)
        {
            Operations.Add($"restore:{stagedDeletion.OriginalStorageKey}");
            return Task.CompletedTask;
        }

        public Task CleanupAsync(StagedUpload stagedUpload)
        {
            Operations.Add("cleanup-upload");
            return Task.CompletedTask;
        }

        public Task CleanupAsync(StagedDeletion stagedDeletion)
        {
            Operations.Add($"cleanup-deletion:{stagedDeletion.OriginalStorageKey}");
            return Task.CompletedTask;
        }
    }
}
