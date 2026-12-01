namespace Application.Sync;

// Copies that follow a source (library items now, group materials later) and get its updates
public class CopySyncOptions
{
    public const string SectionName = "CopySync";

    // New library copies are locked and follow the library. Off until updates and the screens for them are ready
    public bool LockNewCopies { get; set; }

    // Copies updated in one go by the background job
    public int BatchSize { get; set; } = 100;

    // When the background job looks for copies an update missed
    public string CatchUpCron { get; set; } = "0 4 * * *";
}
