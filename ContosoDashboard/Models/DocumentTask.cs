namespace ContosoDashboard.Models;

public class DocumentTask
{
    public int DocumentTaskId { get; set; }
    public int DocumentId { get; set; }
    public int TaskId { get; set; }
    public int AttachedByUserId { get; set; }
    public DateTime AttachedAtUtc { get; set; }

    public Document Document { get; set; } = null!;
    public TaskItem Task { get; set; } = null!;
    public User AttachedByUser { get; set; } = null!;
}