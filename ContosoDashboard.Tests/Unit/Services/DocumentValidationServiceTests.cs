using ContosoDashboard.Models;
using ContosoDashboard.Services;

namespace ContosoDashboard.Tests.Unit.Services;

public sealed class DocumentValidationServiceTests
{
    private readonly DocumentValidationService _service = new();

    [Fact]
    public async Task ValidateAsync_AcceptsValidPdfAndNormalizesMetadata()
    {
        var request = CreateRequest(
            "%PDF-1.7\ncontent"u8.ToArray(),
            fileName: " report.pdf ",
            contentType: "application/pdf",
            title: "  Quarterly Report  ",
            tags: [" Finance ", "Q1"]);

        var result = await _service.ValidateAsync(request, TestContext.Current.CancellationToken);

        Assert.True(result.IsValid);
        Assert.Equal(".pdf", result.CanonicalExtension);
        Assert.Equal("report.pdf", result.SafeOriginalFileName);
        Assert.Equal("Quarterly Report", result.NormalizedTitle);
        Assert.Equal(["FINANCE", "Q1"], result.NormalizedTags);
    }

    [Theory]
    [InlineData("report.exe", "application/octet-stream", "MZ")]
    [InlineData("report.pdf", "text/plain", "%PDF-1.7")]
    [InlineData("report.pdf", "application/pdf", "not a pdf")]
    public async Task ValidateAsync_RejectsUnsupportedOrMismatchedContent(
        string fileName,
        string contentType,
        string content)
    {
        var result = await _service.ValidateAsync(CreateRequest(
            System.Text.Encoding.UTF8.GetBytes(content),
            fileName,
            contentType), TestContext.Current.CancellationToken);

        Assert.False(result.IsValid);
        Assert.NotEmpty(result.Errors);
    }

    [Fact]
    public async Task ValidateAsync_RejectsFilesOver25MiB()
    {
        var request = WithSize(CreateRequest("%PDF-"u8.ToArray()), 26_214_401);

        var result = await _service.ValidateAsync(request, TestContext.Current.CancellationToken);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.Contains("25 MB", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ValidateAsync_RejectsMissingMetadataInvalidCategoryAndTags()
    {
        var request = CreateRequest(
            "%PDF-"u8.ToArray(),
            title: " ",
            category: "Unknown",
            tags: Enumerable.Range(1, 20).Select(index => $"tag-{index}").Append("TAG-1").ToArray());

        var result = await _service.ValidateAsync(request, TestContext.Current.CancellationToken);

        Assert.False(result.IsValid);
        Assert.True(result.Errors.Count >= 3);
    }

    private static DocumentUploadRequest CreateRequest(
        byte[] content,
        string fileName = "report.pdf",
        string contentType = "application/pdf",
        string title = "Report",
        string category = DocumentCategories.Reports,
        IReadOnlyCollection<string>? tags = null) => new()
    {
        Content = new MemoryStream(content),
        OriginalFileName = fileName,
        DeclaredContentType = contentType,
        FileSizeBytes = content.LongLength,
        Title = title,
        Category = category,
        Tags = tags ?? []
    };

    private static DocumentUploadRequest WithSize(DocumentUploadRequest request, long size) => new()
    {
        Content = request.Content,
        OriginalFileName = request.OriginalFileName,
        DeclaredContentType = request.DeclaredContentType,
        FileSizeBytes = size,
        Title = request.Title,
        Description = request.Description,
        Category = request.Category,
        ProjectId = request.ProjectId,
        Tags = request.Tags
    };
}