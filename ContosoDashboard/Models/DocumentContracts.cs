namespace ContosoDashboard.Models;

public sealed class DocumentUploadRequest
{
    public required Stream Content { get; init; }
    public required string OriginalFileName { get; init; }
    public required string DeclaredContentType { get; init; }
    public required long FileSizeBytes { get; init; }
    public required string Title { get; init; }
    public string? Description { get; init; }
    public required string Category { get; init; }
    public int? ProjectId { get; init; }
    public IReadOnlyCollection<string> Tags { get; init; } = [];
}

public sealed record DocumentUploadResult(
    string OriginalFileName,
    bool Succeeded,
    int? DocumentId,
    string Message);

public sealed record DocumentValidationResult(
    bool IsValid,
    string? CanonicalExtension,
    string? ValidatedContentType,
    string? SafeOriginalFileName,
    string? NormalizedTitle,
    string? NormalizedDescription,
    IReadOnlyList<string> NormalizedTags,
    IReadOnlyList<string> Errors)
{
    public static DocumentValidationResult Failure(params string[] errors) =>
        new(false, null, null, null, null, null, [], errors);
}

public sealed record DocumentListItem(
    int DocumentId,
    string Title,
    string Category,
    string OriginalFileName,
    long FileSizeBytes,
    string ContentType,
    DateTime UploadedAtUtc,
    int UploadedByUserId,
    string UploadedByName,
    int? ProjectId,
    string? ProjectName,
    bool CanEditMetadata,
    bool CanReplace,
    bool CanDelete,
    bool CanShare);

public sealed class DocumentQuery
{
    public DocumentView View { get; init; } = DocumentView.Mine;
    public string? Search { get; init; }
    public string? Category { get; init; }
    public int? ProjectId { get; init; }
    public DateTime? UploadedFromUtc { get; init; }
    public DateTime? UploadedToUtc { get; init; }
    public DocumentSortField SortBy { get; init; } = DocumentSortField.UploadedAt;
    public SortDirection Direction { get; init; } = SortDirection.Descending;
    public int MaximumResults { get; init; } = 100;
}

public enum DocumentView
{
    Mine,
    Project,
    Shared
}

public enum DocumentSortField
{
    UploadedAt,
    Title,
    Category,
    FileSize
}

public enum SortDirection
{
    Ascending,
    Descending
}