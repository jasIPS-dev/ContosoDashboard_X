using System.Diagnostics;
using ContosoDashboard.Data;
using ContosoDashboard.Models;
using ContosoDashboard.Services;
using Microsoft.EntityFrameworkCore;

namespace ContosoDashboard.Tests.Integration.Services;

public sealed class DocumentSearchTests
{
    [Theory]
    [InlineData("quarterly", "Quarterly Plan")]
    [InlineData("roadmap details", "Quarterly Plan")]
    [InlineData("FINANCE", "Quarterly Plan")]
    [InlineData("Ni Kang", "Quarterly Plan")]
    [InlineData("ContosoDashboard", "Quarterly Plan")]
    public async Task Search_MatchesAllSupportedMetadata(string search, string expectedTitle)
    {
        await using var fixture = await QueryFixture.CreateAsync();
        await using var context = fixture.CreateContext();
        var service = QueryFixture.CreateService(context, 1, UserRole.Administrator, "IT");

        var results = await service.SearchAsync(new DocumentQuery
        {
            View = DocumentView.Project,
            Search = search
        }, TestContext.Current.CancellationToken);

        Assert.Contains(results, result => result.Title == expectedTitle);
    }

    [Fact]
    public async Task Filters_ApplyCategoryProjectAndInclusiveDateRange()
    {
        await using var fixture = await QueryFixture.CreateAsync();
        await using var context = fixture.CreateContext();
        var service = QueryFixture.CreateService(context, 1, UserRole.Administrator, "IT");

        var results = await service.SearchAsync(new DocumentQuery
        {
            View = DocumentView.Project,
            Category = DocumentCategories.Reports,
            ProjectId = 1,
            UploadedFromUtc = QueryFixture.ReferenceTime.AddDays(-3),
            UploadedToUtc = QueryFixture.ReferenceTime.AddDays(-1)
        }, TestContext.Current.CancellationToken);

        Assert.Equal(["Quarterly Plan"], results.Select(result => result.Title));
    }

    [Theory]
    [InlineData(DocumentSortField.Title, SortDirection.Ascending)]
    [InlineData(DocumentSortField.UploadedAt, SortDirection.Descending)]
    [InlineData(DocumentSortField.Category, SortDirection.Ascending)]
    [InlineData(DocumentSortField.FileSize, SortDirection.Descending)]
    public async Task Sorts_InRequestedDirection(DocumentSortField field, SortDirection direction)
    {
        await using var fixture = await QueryFixture.CreateAsync();
        await using var context = fixture.CreateContext();
        var service = QueryFixture.CreateService(context, 1, UserRole.Administrator, "IT");

        var results = await service.SearchAsync(new DocumentQuery
        {
            View = DocumentView.Project,
            SortBy = field,
            Direction = direction
        }, TestContext.Current.CancellationToken);

        Assert.True(results.Count >= 2);
        var values = results.Select(result => field switch
        {
            DocumentSortField.Title => result.Title,
            DocumentSortField.UploadedAt => result.UploadedAtUtc.Ticks.ToString("D20"),
            DocumentSortField.Category => result.Category,
            _ => result.FileSizeBytes.ToString("D20")
        }).ToArray();
        var expected = direction == SortDirection.Ascending
            ? values.Order(StringComparer.OrdinalIgnoreCase).ToArray()
            : values.OrderDescending(StringComparer.OrdinalIgnoreCase).ToArray();
        Assert.Equal(expected, values);
    }

    [Fact]
    public async Task Search_EscapesSqlWildcardCharacters()
    {
        await using var fixture = await QueryFixture.CreateAsync();
        await using var context = fixture.CreateContext();
        var service = QueryFixture.CreateService(context, 1, UserRole.Administrator, "IT");

        var results = await service.SearchAsync(new DocumentQuery
        {
            View = DocumentView.Project,
            Search = "%_[]"
        }, TestContext.Current.CancellationToken);

        Assert.Empty(results);
    }

    [Fact]
    public async Task Results_AreBoundedAndNoTrackingWithinPerformanceTarget()
    {
        await using var fixture = await QueryFixture.CreateAsync(additionalDocuments: 500);
        await using var context = fixture.CreateContext();
        var service = QueryFixture.CreateService(context, 1, UserRole.Administrator, "IT");
        var stopwatch = Stopwatch.StartNew();

        var results = await service.SearchAsync(new DocumentQuery
        {
            View = DocumentView.Project,
            MaximumResults = 75
        }, TestContext.Current.CancellationToken);

        stopwatch.Stop();
        Assert.Equal(75, results.Count);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(2), $"Search took {stopwatch.Elapsed}.");
        Assert.Empty(context.ChangeTracker.Entries<Document>());
    }
}

internal sealed class QueryFixture : IAsyncDisposable
{
    private readonly DocumentDatabaseFixture _databaseFixture = new();
    public static readonly DateTime ReferenceTime = new(2026, 7, 28, 12, 0, 0, DateTimeKind.Utc);

    public static async Task<QueryFixture> CreateAsync(int additionalDocuments = 0)
    {
        var fixture = new QueryFixture();
        await fixture._databaseFixture.InitializeAsync();
        await using var context = fixture.CreateContext();

        var outsideUser = new User
        {
            Email = "outside@contoso.test",
            DisplayName = "Outside User",
            Department = "Sales",
            JobTitle = "Employee",
            Role = UserRole.Employee
        };
        context.Users.Add(outsideUser);
        await context.SaveChangesAsync();

        var outsideProject = new Project
        {
            Name = "Unrelated Initiative",
            Description = "Outside project",
            ProjectManagerId = outsideUser.UserId,
            Status = ProjectStatus.Active
        };
        context.Projects.Add(outsideProject);
        await context.SaveChangesAsync();

        var documents = new List<Document>
        {
            CreateDocument("Owner Personal", 4, null, DocumentCategories.PersonalFiles, -1, "private notes"),
            CreateDocument("Owner Project", 4, 1, DocumentCategories.ProjectDocuments, -2, "owner project content"),
            CreateDocument("Quarterly Plan", 4, 1, DocumentCategories.Reports, -2, "roadmap details", "finance"),
            CreateDocument("Manager Project", 2, 1, DocumentCategories.Presentations, -4, "slides"),
            CreateDocument("Unrelated Project", outsideUser.UserId, outsideProject.ProjectId, DocumentCategories.Other, -3, "outside"),
            CreateDocument("Direct Share", 2, null, DocumentCategories.Reports, -5, "direct"),
            CreateDocument("Department Share", 2, null, DocumentCategories.TeamResources, -6, "engineering"),
            CreateDocument("Other Department Share", outsideUser.UserId, null, DocumentCategories.TeamResources, -7, "sales")
        };
        context.Documents.AddRange(documents);
        await context.SaveChangesAsync();

        var direct = documents.Single(document => document.Title == "Direct Share");
        var department = documents.Single(document => document.Title == "Department Share");
        var otherDepartment = documents.Single(document => document.Title == "Other Department Share");
        context.DocumentShares.AddRange(
            new DocumentShare { DocumentId = direct.DocumentId, RecipientUserId = 4, SharedByUserId = 2, SharedAtUtc = ReferenceTime },
            new DocumentShare { DocumentId = department.DocumentId, RecipientDepartment = "Engineering", SharedByUserId = 2, SharedAtUtc = ReferenceTime },
            new DocumentShare { DocumentId = otherDepartment.DocumentId, RecipientDepartment = "Sales", SharedByUserId = outsideUser.UserId, SharedAtUtc = ReferenceTime });

        for (var index = 0; index < additionalDocuments; index++)
        {
            context.Documents.Add(CreateDocument(
                $"Performance {index:D3}",
                4,
                1,
                DocumentCategories.Reports,
                -index,
                "performance seed"));
        }

        await context.SaveChangesAsync();
        return fixture;
    }

    public ApplicationDbContext CreateContext() => _databaseFixture.CreateContext();

    public static DocumentService CreateService(
        ApplicationDbContext context,
        int userId,
        UserRole role,
        string department) => new(
            context,
            new UnusedStorage(),
            new UnusedScanner(),
            new DocumentValidationService(),
            new QueryCurrentUserContext(new CurrentUser(userId, $"User {userId}", role.ToString(), department)));

    public ValueTask DisposeAsync() => _databaseFixture.DisposeAsync();

    private static Document CreateDocument(
        string title,
        int uploaderId,
        int? projectId,
        string category,
        int dayOffset,
        string description,
        string? tag = null)
    {
        var document = new Document
        {
            Title = title,
            Description = description,
            Category = category,
            OriginalFileName = $"{title}.pdf",
            StorageKey = $"{uploaderId}/{projectId?.ToString() ?? "personal"}/{Guid.NewGuid():N}.pdf",
            FileSizeBytes = Math.Abs(dayOffset) * 1000 + 100,
            ContentType = "application/pdf",
            FileExtension = ".pdf",
            UploadedAtUtc = ReferenceTime.AddDays(dayOffset),
            UpdatedAtUtc = ReferenceTime.AddDays(dayOffset),
            UploadedByUserId = uploaderId,
            ProjectId = projectId
        };
        if (tag is not null)
        {
            document.Tags.Add(new DocumentTag { Value = tag, NormalizedValue = tag.ToUpperInvariant() });
        }

        return document;
    }

    private sealed class QueryCurrentUserContext(CurrentUser user) : ICurrentUserContext
    {
        public Task<CurrentUser?> GetCurrentUserAsync() => Task.FromResult<CurrentUser?>(user);
    }

    private sealed class UnusedScanner : IMalwareScanService
    {
        public Task<MalwareScanResult> ScanAsync(string filePath, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    private sealed class UnusedStorage : IFileStorageService
    {
        public Task<StagedUpload> StageAsync(Stream content, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<string> PromoteAsync(StagedUpload stagedUpload, int userId, int? projectId, string extension, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<Stream?> OpenReadAsync(string storageKey, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task DeleteAsync(string storageKey, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<StagedDeletion?> MoveForDeletionAsync(string storageKey, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task RestoreAsync(StagedDeletion stagedDeletion, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task CleanupAsync(StagedUpload stagedUpload) => throw new NotSupportedException();
        public Task CleanupAsync(StagedDeletion stagedDeletion) => throw new NotSupportedException();
    }
}