using System.ComponentModel.DataAnnotations;

namespace ContosoDashboard.Models;

public class DocumentActivity
{
    public long DocumentActivityId { get; set; }
    public int DocumentId { get; set; }

    [Required, MaxLength(255)]
    public string DocumentTitleSnapshot { get; set; } = string.Empty;

    [MaxLength(255)]
    public string? OriginalFileNameSnapshot { get; set; }

    [MaxLength(255)]
    public string? ContentTypeSnapshot { get; set; }

    public int UploaderUserIdSnapshot { get; set; }
    public int ActorUserId { get; set; }

    [Required, MaxLength(20)]
    public string Action { get; set; } = string.Empty;

    public DateTime OccurredAtUtc { get; set; }

    [MaxLength(1000)]
    public string? Details { get; set; }

    public User ActorUser { get; set; } = null!;
}

public static class DocumentActivityActions
{
    public const string Upload = "Upload";
    public const string Download = "Download";
    public const string Delete = "Delete";
    public const string Share = "Share";
}