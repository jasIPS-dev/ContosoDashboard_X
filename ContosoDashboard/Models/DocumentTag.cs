using System.ComponentModel.DataAnnotations;

namespace ContosoDashboard.Models;

public class DocumentTag
{
    public const int MaximumTagsPerDocument = 20;
    public const int MaximumValueLength = 50;

    public int DocumentTagId { get; set; }
    public int DocumentId { get; set; }

    [Required, MaxLength(MaximumValueLength)]
    public string Value { get; set; } = string.Empty;

    [Required, MaxLength(MaximumValueLength)]
    public string NormalizedValue { get; set; } = string.Empty;

    public Document Document { get; set; } = null!;
}