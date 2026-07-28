using System.ComponentModel.DataAnnotations;

namespace ContosoDashboard.Models;

public class Document
{
    public int DocumentId { get; set; }

    [Required, MaxLength(255)]
    public string Title { get; set; } = string.Empty;

    [MaxLength(2000)]
    public string? Description { get; set; }

    [Required, MaxLength(50)]
    public string Category { get; set; } = string.Empty;

    [Required, MaxLength(255)]
    public string OriginalFileName { get; set; } = string.Empty;

    [Required, MaxLength(500)]
    public string StorageKey { get; set; } = string.Empty;

    public long FileSizeBytes { get; set; }

    [Required, MaxLength(255)]
    public string ContentType { get; set; } = string.Empty;

    [Required, MaxLength(10)]
    public string FileExtension { get; set; } = string.Empty;

    public DateTime UploadedAtUtc { get; set; }
    public DateTime UpdatedAtUtc { get; set; }
    public int UploadedByUserId { get; set; }
    public int? ProjectId { get; set; }

    public User UploadedByUser { get; set; } = null!;
    public Project? Project { get; set; }
    public ICollection<DocumentTag> Tags { get; set; } = new List<DocumentTag>();
    public ICollection<DocumentShare> Shares { get; set; } = new List<DocumentShare>();
    public ICollection<DocumentTask> DocumentTasks { get; set; } = new List<DocumentTask>();
}

public static class DocumentCategories
{
    public const string ProjectDocuments = "Project Documents";
    public const string TeamResources = "Team Resources";
    public const string PersonalFiles = "Personal Files";
    public const string Reports = "Reports";
    public const string Presentations = "Presentations";
    public const string Other = "Other";

    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        ProjectDocuments,
        TeamResources,
        PersonalFiles,
        Reports,
        Presentations,
        Other
    };
}