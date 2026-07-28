using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using ContosoDashboard.Data;
using ContosoDashboard.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ContosoDashboard.Tests.Integration.Controllers;

public sealed class DocumentsControllerTests : IClassFixture<DocumentsApiFactory>
{
    private const int OwnerUserId = 4;          // Ni Kang, Employee, Engineering (seeded)
    private const int UnauthorizedUserId = 2;   // Camille Nicole, ProjectManager, Engineering (seeded; no path to a personal doc)

    private readonly DocumentsApiFactory _factory;

    public DocumentsControllerTests(DocumentsApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Download_AsOwner_ReturnsAttachmentWithPersistedMetadata()
    {
        var client = CreateClient(OwnerUserId);

        var response = await client.GetAsync(
            $"/api/documents/{_factory.DownloadPdfDocumentId}/download",
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(DocumentsApiFactory.PdfBytes.Length, response.Content.Headers.ContentLength);
        Assert.Equal("attachment", response.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Contains("quarterly", response.Content.Headers.ContentDisposition!.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.True(response.Headers.CacheControl?.Private);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Contains("nosniff", response.Headers.GetValues("X-Content-Type-Options"));
        Assert.Equal(
            DocumentsApiFactory.PdfBytes,
            await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken));

        Assert.Equal(1, await CountDownloadActivitiesAsync(_factory.DownloadPdfDocumentId));
    }

    [Fact]
    public async Task Preview_Pdf_ReturnsInlineContentWithPrivateCaching()
    {
        var client = CreateClient(OwnerUserId);

        var response = await client.GetAsync(
            $"/api/documents/{_factory.PreviewPdfDocumentId}/preview",
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("inline", response.Content.Headers.ContentDisposition?.DispositionType);
        Assert.True(response.Headers.CacheControl?.Private);
        Assert.True(response.Headers.CacheControl?.NoStore);

        Assert.Equal(1, await CountDownloadActivitiesAsync(_factory.PreviewPdfDocumentId));
    }

    [Fact]
    public async Task Preview_UnsupportedType_Returns415WithoutActivity()
    {
        var client = CreateClient(OwnerUserId);

        var response = await client.GetAsync(
            $"/api/documents/{_factory.DocxDocumentId}/preview",
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.Equal(0, await CountDownloadActivitiesAsync(_factory.DocxDocumentId));
    }

    [Theory]
    [InlineData("download")]
    [InlineData("preview")]
    public async Task AnonymousRequest_IsChallengedWithoutContent(string action)
    {
        var client = CreateClient(userId: null);

        var response = await client.GetAsync(
            $"/api/documents/{_factory.DownloadPdfDocumentId}/{action}",
            TestContext.Current.CancellationToken);

        // The cookie challenge for API endpoints yields 401 (no redirect body); either
        // form is contract-compliant ("401/challenge") and never leaks document content.
        Assert.True(
            response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Found,
            $"Expected 401 or 302 challenge but got {(int)response.StatusCode}.");
        var body = await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken);
        Assert.DoesNotContain("%PDF", System.Text.Encoding.ASCII.GetString(body), StringComparison.Ordinal);
    }

    [Fact]
    public async Task MissingAndUnauthorizedDocuments_AreIndistinguishable404s()
    {
        var unauthorizedClient = CreateClient(UnauthorizedUserId, role: "ProjectManager");
        var ownerClient = CreateClient(OwnerUserId);
        var cancellationToken = TestContext.Current.CancellationToken;

        var unauthorizedResponse = await unauthorizedClient.GetAsync(
            $"/api/documents/{_factory.IdorPdfDocumentId}/download", cancellationToken);
        var missingResponse = await ownerClient.GetAsync(
            "/api/documents/999999/download", cancellationToken);
        var unauthorizedPreview = await unauthorizedClient.GetAsync(
            $"/api/documents/{_factory.IdorPdfDocumentId}/preview", cancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, unauthorizedResponse.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missingResponse.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unauthorizedPreview.StatusCode);
        Assert.Equal(unauthorizedResponse.StatusCode, missingResponse.StatusCode);
        Assert.Equal(0, await CountDownloadActivitiesAsync(_factory.IdorPdfDocumentId));
    }

    [Fact]
    public async Task Download_AuthorizedButStorageContentMissing_Returns404()
    {
        var client = CreateClient(OwnerUserId);

        var response = await client.GetAsync(
            $"/api/documents/{_factory.MissingFileDocumentId}/download",
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(0, await CountDownloadActivitiesAsync(_factory.MissingFileDocumentId));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("abc")]
    public async Task MalformedOrNonPositiveIds_Return400(string documentId)
    {
        var client = CreateClient(OwnerUserId);

        var response = await client.GetAsync(
            $"/api/documents/{documentId}/download",
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private HttpClient CreateClient(int? userId, string role = "Employee", string department = "Engineering")
    {
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("https://localhost")
        });

        if (userId is int id)
        {
            client.DefaultRequestHeaders.Add(TestUserAuthenticationHandler.UserIdHeader, id.ToString());
            client.DefaultRequestHeaders.Add(TestUserAuthenticationHandler.RoleHeader, role);
            client.DefaultRequestHeaders.Add(TestUserAuthenticationHandler.DepartmentHeader, department);
        }

        return client;
    }

    private async Task<int> CountDownloadActivitiesAsync(int documentId)
    {
        using var scope = _factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await context.DocumentActivities.CountAsync(
            activity => activity.DocumentId == documentId && activity.Action == DocumentActivityActions.Download,
            TestContext.Current.CancellationToken);
    }
}

public sealed class DocumentsApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public static readonly byte[] PdfBytes = "%PDF-1.4 integration test content"u8.ToArray();

    private readonly string _databaseName = $"ContosoDashboardApiTests_{Guid.NewGuid():N}";
    private readonly string _storageFolderName = $"AppData/test-{Guid.NewGuid():N}";
    private string? _storageRootFullPath;

    public int DownloadPdfDocumentId { get; private set; }
    public int PreviewPdfDocumentId { get; private set; }
    public int DocxDocumentId { get; private set; }
    public int IdorPdfDocumentId { get; private set; }
    public int MissingFileDocumentId { get; private set; }

    private string ConnectionString =>
        $"Server=(localdb)\\mssqllocaldb;Database={_databaseName};Trusted_Connection=True;MultipleActiveResultSets=true";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:DefaultConnection", ConnectionString);
        builder.UseSetting("DocumentStorage:RootPath", $"{_storageFolderName}/uploads");
        builder.UseSetting("DocumentStorage:StagingPath", $"{_storageFolderName}/upload-staging");
        builder.UseSetting("DocumentStorage:DeletionStagingPath", $"{_storageFolderName}/deletion-staging");

        builder.ConfigureTestServices(services =>
        {
            services.AddAuthentication()
                .AddScheme<AuthenticationSchemeOptions, TestUserAuthenticationHandler>(
                    TestUserAuthenticationHandler.SchemeName, _ => { });
            services.PostConfigure<AuthenticationOptions>(options =>
                options.DefaultAuthenticateScheme = TestUserAuthenticationHandler.SchemeName);
        });
    }

    public async ValueTask InitializeAsync()
    {
        var environment = Services.GetRequiredService<IHostEnvironment>();
        _storageRootFullPath = Path.GetFullPath(Path.Combine(
            environment.ContentRootPath,
            _storageFolderName.Replace('/', Path.DirectorySeparatorChar)));
        var uploadsRoot = Path.Combine(_storageRootFullPath, "uploads");

        using var scope = Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var documents = new Dictionary<string, Document>
        {
            ["download"] = CreateDocument("quarterly report.pdf", "application/pdf", ".pdf"),
            ["preview"] = CreateDocument("preview sample.pdf", "application/pdf", ".pdf"),
            ["docx"] = CreateDocument("meeting notes.docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document", ".docx"),
            ["idor"] = CreateDocument("private plan.pdf", "application/pdf", ".pdf"),
            ["missing"] = CreateDocument("ghost file.pdf", "application/pdf", ".pdf")
        };

        context.Documents.AddRange(documents.Values);
        await context.SaveChangesAsync();

        DownloadPdfDocumentId = documents["download"].DocumentId;
        PreviewPdfDocumentId = documents["preview"].DocumentId;
        DocxDocumentId = documents["docx"].DocumentId;
        IdorPdfDocumentId = documents["idor"].DocumentId;
        MissingFileDocumentId = documents["missing"].DocumentId;

        foreach (var (key, document) in documents)
        {
            if (key == "missing")
            {
                continue;
            }

            var filePath = Path.Combine(uploadsRoot, document.StorageKey.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
            await File.WriteAllBytesAsync(filePath, PdfBytes);
        }
    }

    public override async ValueTask DisposeAsync()
    {
        using (var scope = Services.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await context.Database.EnsureDeletedAsync();
        }

        if (_storageRootFullPath is not null && Directory.Exists(_storageRootFullPath))
        {
            Directory.Delete(_storageRootFullPath, recursive: true);
        }

        await base.DisposeAsync();
    }

    private static Document CreateDocument(string fileName, string contentType, string extension)
    {
        var now = DateTime.UtcNow;
        return new Document
        {
            Title = Path.GetFileNameWithoutExtension(fileName),
            Category = DocumentCategories.Reports,
            OriginalFileName = fileName,
            StorageKey = $"4/personal/{Guid.NewGuid():N}{extension}",
            FileSizeBytes = PdfBytes.Length,
            ContentType = contentType,
            FileExtension = extension,
            UploadedAtUtc = now,
            UpdatedAtUtc = now,
            UploadedByUserId = 4
        };
    }
}

public sealed class TestUserAuthenticationHandler : AuthenticationHandler<AuthenticationSchemeOptions>
{
    public const string SchemeName = "TestUser";
    public const string UserIdHeader = "X-Test-UserId";
    public const string RoleHeader = "X-Test-Role";
    public const string DepartmentHeader = "X-Test-Department";

    public TestUserAuthenticationHandler(
        IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory logger,
        UrlEncoder encoder)
        : base(options, logger, encoder)
    {
    }

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var userId = Request.Headers[UserIdHeader].ToString();
        if (string.IsNullOrEmpty(userId))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, userId),
            new(ClaimTypes.Name, $"Test User {userId}"),
            new(ClaimTypes.Role, Request.Headers[RoleHeader].ToString() is { Length: > 0 } role ? role : "Employee")
        };

        var department = Request.Headers[DepartmentHeader].ToString();
        if (!string.IsNullOrEmpty(department))
        {
            claims.Add(new Claim("Department", department));
        }

        var identity = new ClaimsIdentity(claims, SchemeName, ClaimTypes.Name, ClaimTypes.Role);
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}
