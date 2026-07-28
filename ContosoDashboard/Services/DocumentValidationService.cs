using ContosoDashboard.Models;

namespace ContosoDashboard.Services;

public interface IDocumentValidationService
{
    Task<DocumentValidationResult> ValidateAsync(
        DocumentUploadRequest request,
        CancellationToken cancellationToken = default);

    DocumentValidationResult ValidateMetadata(DocumentMetadataUpdateRequest request);
}

public sealed class DocumentValidationService : IDocumentValidationService
{
    private const long MaximumFileSizeBytes = 25 * 1024 * 1024;

    private static readonly IReadOnlyDictionary<string, FileRule> FileRules =
        new Dictionary<string, FileRule>(StringComparer.OrdinalIgnoreCase)
        {
            [".pdf"] = new("application/pdf", header => StartsWith(header, "%PDF-"u8)),
            [".doc"] = new("application/msword", HasOleSignature),
            [".docx"] = new("application/vnd.openxmlformats-officedocument.wordprocessingml.document", HasZipSignature),
            [".xls"] = new("application/vnd.ms-excel", HasOleSignature),
            [".xlsx"] = new("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", HasZipSignature),
            [".ppt"] = new("application/vnd.ms-powerpoint", HasOleSignature),
            [".pptx"] = new("application/vnd.openxmlformats-officedocument.presentationml.presentation", HasZipSignature),
            [".txt"] = new("text/plain", header => !header.Contains((byte)0)),
            [".jpg"] = new("image/jpeg", HasJpegSignature),
            [".jpeg"] = new("image/jpeg", HasJpegSignature),
            [".png"] = new("image/png", header => StartsWith(header, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
        };

    public async Task<DocumentValidationResult> ValidateAsync(
        DocumentUploadRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var errors = new List<string>();

        var safeFileName = Path.GetFileName(request.OriginalFileName.Trim());
        if (string.IsNullOrWhiteSpace(safeFileName) || safeFileName.Length > 255)
        {
            errors.Add("A valid file name of 255 characters or fewer is required.");
        }

        var extension = Path.GetExtension(safeFileName).ToLowerInvariant();
        FileRules.TryGetValue(extension, out var fileRule);
        if (fileRule is null)
        {
            errors.Add("The file extension is not supported.");
        }
        else if (!string.Equals(request.DeclaredContentType.Trim(), fileRule.ContentType, StringComparison.OrdinalIgnoreCase))
        {
            errors.Add("The declared file type does not match the file extension.");
        }

        if (request.FileSizeBytes <= 0)
        {
            errors.Add("The file is empty.");
        }
        else if (request.FileSizeBytes > MaximumFileSizeBytes)
        {
            errors.Add("The file exceeds the 25 MB limit.");
        }

        var (title, description) = ValidateTitleDescriptionAndCategory(
            request.Title, request.Description, request.Category, errors);
        var normalizedTags = NormalizeTags(request.Tags, errors);

        if (fileRule is not null && request.FileSizeBytes is > 0 and <= MaximumFileSizeBytes)
        {
            var header = await ReadHeaderAsync(request.Content, cancellationToken);
            if (!fileRule.HasValidSignature(header))
            {
                errors.Add("The file content does not match its extension.");
            }
        }

        return new(
            errors.Count == 0,
            fileRule is null ? null : extension,
            fileRule?.ContentType,
            safeFileName,
            title,
            description,
            normalizedTags,
            errors);
    }

    public DocumentValidationResult ValidateMetadata(DocumentMetadataUpdateRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var errors = new List<string>();
        var (title, description) = ValidateTitleDescriptionAndCategory(
            request.Title, request.Description, request.Category, errors);
        var normalizedTags = NormalizeTags(request.Tags, errors);

        return new(
            errors.Count == 0,
            null,
            null,
            null,
            title,
            description,
            normalizedTags,
            errors);
    }

    private static (string Title, string? Description) ValidateTitleDescriptionAndCategory(
        string title,
        string? description,
        string category,
        ICollection<string> errors)
    {
        var trimmedTitle = title.Trim();
        if (trimmedTitle.Length is < 1 or > 255)
        {
            errors.Add("A title between 1 and 255 characters is required.");
        }

        var trimmedDescription = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        if (trimmedDescription?.Length > 2000)
        {
            errors.Add("The description cannot exceed 2,000 characters.");
        }

        if (!DocumentCategories.All.Contains(category))
        {
            errors.Add("A valid document category is required.");
        }

        return (trimmedTitle, trimmedDescription);
    }

    private static IReadOnlyList<string> NormalizeTags(
        IReadOnlyCollection<string> tags,
        ICollection<string> errors)
    {
        if (tags.Count > DocumentTag.MaximumTagsPerDocument)
        {
            errors.Add($"A document can have at most {DocumentTag.MaximumTagsPerDocument} tags.");
        }

        var normalizedTags = new List<string>(Math.Min(tags.Count, DocumentTag.MaximumTagsPerDocument));
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var tag in tags)
        {
            var value = tag.Trim();
            if (value.Length is < 1 or > DocumentTag.MaximumValueLength)
            {
                errors.Add($"Each tag must be between 1 and {DocumentTag.MaximumValueLength} characters.");
                continue;
            }

            var normalizedValue = value.ToUpperInvariant();
            if (!seen.Add(normalizedValue))
            {
                errors.Add("Duplicate tags are not allowed.");
                continue;
            }

            normalizedTags.Add(normalizedValue);
        }

        return normalizedTags;
    }

    private static async Task<byte[]> ReadHeaderAsync(Stream content, CancellationToken cancellationToken)
    {
        if (!content.CanRead)
        {
            return [];
        }

        var originalPosition = content.CanSeek ? content.Position : (long?)null;
        if (content.CanSeek)
        {
            content.Position = 0;
        }

        try
        {
            var header = new byte[8];
            var bytesRead = await content.ReadAsync(header, cancellationToken);
            return header[..bytesRead];
        }
        finally
        {
            if (originalPosition.HasValue)
            {
                content.Position = originalPosition.Value;
            }
        }
    }

    private static bool HasOleSignature(byte[] header) =>
        StartsWith(header, [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1]);

    private static bool HasZipSignature(byte[] header) =>
        StartsWith(header, [0x50, 0x4B, 0x03, 0x04]) ||
        StartsWith(header, [0x50, 0x4B, 0x05, 0x06]) ||
        StartsWith(header, [0x50, 0x4B, 0x07, 0x08]);

    private static bool HasJpegSignature(byte[] header) =>
        StartsWith(header, [0xFF, 0xD8, 0xFF]);

    private static bool StartsWith(ReadOnlySpan<byte> value, ReadOnlySpan<byte> prefix) =>
        value.StartsWith(prefix);

    private sealed record FileRule(string ContentType, Func<byte[], bool> HasValidSignature);
}