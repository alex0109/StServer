namespace Application.Interfaces;

// Older rows the activity log is rebuilt from, one table each
public enum MaterialActivitySource
{
    AttemptAnswers,
    TodayQuestions,
    Flashcards,
    Words,
    Notes,
    Essays,
    Completions,
}

// Last source row id of the batch (null when there were none left) and how many events it added
public sealed record MaterialActivityBatch(Guid? LastId, int Added);

public interface IMaterialActivityRepository
{
    // Turns the next rows of a source, after the given id, into events. Existing keys are skipped,
    // so a batch can be run again any time
    Task<MaterialActivityBatch> BackfillAsync(MaterialActivitySource source, Guid? afterId, int batchSize);
}
