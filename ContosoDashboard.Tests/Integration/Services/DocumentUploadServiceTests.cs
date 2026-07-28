using ContosoDashboard.Data;
using ContosoDashboard.Models;
using ContosoDashboard.Services;
using Microsoft.EntityFrameworkCore;

namespace ContosoDashboard.Tests.Integration.Services;

public sealed class DocumentUploadServiceTests
{
    [Fact]
    public async Task UploadAsync_StagesValidatesScansPromotesThenPersists()
    {
        await using var fixture = new DocumentDatabaseFixture();
        await fixture.InitializeAsync();
        await using var context = fixture.CreateContext();
        var operations = new List<string>();
        var service = CreateService(context, 4, operations);

        var cancellationToken = TestContext.Current.CancellationToken;
        var results = await service.UploadAsync([CreateRequest("report.pdf")], cancellationToken);

        Assert.True(results.Single().Succeeded);
        Assert.Equal(["stage", "validate", "scan", "promote", "cleanup-upload"], operations);
        Assert.Equal(1, await context.Documents.CountAsync(cancellationToken));
        Assert.Equal(1, await context.DocumentActivities.CountAsync(cancellationToken));
    }

    [Fact]
    public async Task UploadAsync_RejectsUnauthorizedProjectBeforeStaging()
    {
        await using var fixture = new DocumentDatabaseFixture();
        await fixture.InitializeAsync();
        await using var context = fixture.CreateContext();
        var operations = new List<string>();
        var service = CreateService(context, 1, operations);

        var results = await service.UploadAsync(
            [CreateRequest("report.pdf", projectId: 1)],
            TestContext.Current.CancellationToken);

        Assert.False(results.Single().Succeeded);
        Assert.Empty(operations);
        Assert.Empty(context.ChangeTracker.Entries<Document>());
    }

    [Fact]
    public async Task UploadAsync_ProcessesMixedBatchIndependently()
    {
        await using var fixture = new DocumentDatabaseFixture();
        await fixture.InitializeAsync();
        await using var context = fixture.CreateContext();
        var operations = new List<string>();
        var service = CreateService(context, 4, operations, invalidFileName: "bad.pdf");

        var cancellationToken = TestContext.Current.CancellationToken;
        var results = await service.UploadAsync([
            CreateRequest("good.pdf"),
            CreateRequest("bad.pdf")
        ], cancellationToken);

        Assert.True(results[0].Succeeded);
        Assert.False(results[1].Succeeded);
        Assert.Equal(1, await context.Documents.CountAsync(cancellationToken));
    }

    [Fact]
    public async Task UploadAsync_DeletesPromotedFileWhenDatabasePersistenceFails()
    {
        await using var fixture = new DocumentDatabaseFixture();
        await fixture.InitializeAsync();
        await using var context = fixture.CreateContext();
        var operations = new List<string>();
        var service = CreateService(context, 999, operations);

        var results = await service.UploadAsync(
            [CreateRequest("report.pdf")],
            TestContext.Current.CancellationToken);

        Assert.False(results.Single().Succeeded);
        Assert.Contains("delete", operations);
        Assert.Contains("cleanup-upload", operations);
    }

    private static DocumentService CreateService(
        ApplicationDbContext context,
        int userId,
        List<string> operations,
        string? invalidFileName = null)
    {
        return new(
            context,
            new RecordingStorage(operations),
            new RecordingScanner(operations),
            new RecordingValidator(operations, invalidFileName),
            new StubCurrentUserContext(userId));
    }

    private static DocumentUploadRequest CreateRequest(string fileName, int? projectId = null) => new()
    {
        Content = new MemoryStream("%PDF-test"u8.ToArray()),
        OriginalFileName = fileName,
        DeclaredContentType = "application/pdf",
        FileSizeBytes = 9,
        Title = Path.GetFileNameWithoutExtension(fileName),
        Category = DocumentCategories.Reports,
        ProjectId = projectId,
        Tags = ["test"]
    };

    private sealed class StubCurrentUserContext(int userId) : ICurrentUserContext
    {
        public Task<CurrentUser?> GetCurrentUserAsync() =>
            Task.FromResult<CurrentUser?>(new(userId, $"User {userId}", UserRole.Employee.ToString(), "Engineering"));
    }

    private sealed class RecordingValidator(List<string> operations, string? invalidFileName) : IDocumentValidationService
    {
        public Task<DocumentValidationResult> ValidateAsync(DocumentUploadRequest request, CancellationToken cancellationToken = default)
        {
            operations.Add("validate");
            if (request.OriginalFileName == invalidFileName)
            {
                return Task.FromResult(DocumentValidationResult.Failure("Invalid file."));
            }

            return Task.FromResult(new DocumentValidationResult(
                true,
                ".pdf",
                "application/pdf",
                request.OriginalFileName,
                request.Title,
                request.Description,
                ["TEST"],
                []));
        }

        public DocumentValidationResult ValidateMetadata(DocumentMetadataUpdateRequest request) =>
            new(true, null, null, null, request.Title, request.Description, [], []);
    }

    private sealed class RecordingScanner(List<string> operations) : IMalwareScanService
    {
        public Task<MalwareScanResult> ScanAsync(string filePath, CancellationToken cancellationToken = default)
        {
            operations.Add("scan");
            return Task.FromResult(new MalwareScanResult(MalwareScanVerdict.Clean, "Clean"));
        }
    }

    private sealed class RecordingStorage(List<string> operations) : IFileStorageService
    {
        public Task<StagedUpload> StageAsync(Stream content, CancellationToken cancellationToken = default)
        {
            operations.Add("stage");
            return Task.FromResult(new StagedUpload("token", "staged.tmp"));
        }

        public Task<string> PromoteAsync(StagedUpload stagedUpload, int userId, int? projectId, string extension, CancellationToken cancellationToken = default)
        {
            operations.Add("promote");
            return Task.FromResult($"{userId}/personal/{Guid.NewGuid():N}{extension}");
        }

        public Task<Stream?> OpenReadAsync(string storageKey, CancellationToken cancellationToken = default) =>
            Task.FromResult<Stream?>(null);

        public Task DeleteAsync(string storageKey, CancellationToken cancellationToken = default)
        {
            operations.Add("delete");
            return Task.CompletedTask;
        }

        public Task<StagedDeletion?> MoveForDeletionAsync(string storageKey, CancellationToken cancellationToken = default) =>
            Task.FromResult<StagedDeletion?>(null);

        public Task RestoreAsync(StagedDeletion stagedDeletion, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task CleanupAsync(StagedUpload stagedUpload)
        {
            operations.Add("cleanup-upload");
            return Task.CompletedTask;
        }

        public Task CleanupAsync(StagedDeletion stagedDeletion) => Task.CompletedTask;
    }
}