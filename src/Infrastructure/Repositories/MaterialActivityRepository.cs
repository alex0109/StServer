using System.Data;
using Application.Interfaces;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Infrastructure.Repositories;

// Set-based backfill of the activity log. Payload names and enum numbers must match the records in
// Application/MaterialHistory/MaterialActivities.cs, keys must match its *Key methods
public class MaterialActivityRepository : IMaterialActivityRepository
{
    private readonly AppDbContext _db;

    public MaterialActivityRepository(AppDbContext db)
    {
        _db = db;
    }

    public async Task<MaterialActivityBatch> BackfillAsync(MaterialActivitySource source, Guid? afterId, int batchSize)
    {
        var sql = Wrap(Batch(source), Insert(source));

        var connection = (NpgsqlConnection)_db.Database.GetDbConnection();
        var opened = connection.State != ConnectionState.Open;
        if (opened) await connection.OpenAsync();

        try
        {
            await using var command = new NpgsqlCommand(sql, connection);
            command.Parameters.Add(new NpgsqlParameter("after", NpgsqlDbType.Uuid) { Value = (object?)afterId ?? DBNull.Value });
            command.Parameters.Add(new NpgsqlParameter("take", NpgsqlDbType.Integer) { Value = batchSize });

            await using var reader = await command.ExecuteReaderAsync();
            await reader.ReadAsync();

            var lastId = reader.IsDBNull(0) ? (Guid?)null : reader.GetGuid(0);
            return new MaterialActivityBatch(lastId, reader.GetInt32(1));
        }
        finally
        {
            if (opened) await connection.CloseAsync();
        }
    }

    // The next source rows by id; the keyset keeps every batch cheap however far the backfill got
    private static string Wrap(string batch, string insert) => $"""
        WITH batch AS (
            {batch}
              AND (@after IS NULL OR s."Id" > @after)
            ORDER BY s."Id"
            LIMIT @take
        ),
        ins AS (
            INSERT INTO "MaterialActivityEvents"
                ("Id", "UserId", "MaterialId", "Type", "OccurredAt", "Payload", "DedupeKey", "IsBackfilled", "CreatedAt")
            {insert}
            ON CONFLICT ("DedupeKey") DO NOTHING
            RETURNING 1
        )
        SELECT (SELECT "Id" FROM batch ORDER BY "Id" DESC LIMIT 1), (SELECT count(*) FROM ins)::int
        """;

    private static string Batch(MaterialActivitySource source) => source switch
    {
        MaterialActivitySource.AttemptAnswers => """SELECT s."Id" FROM "Results" s WHERE TRUE""",
        MaterialActivitySource.TodayQuestions => """SELECT s."Id" FROM "QuestionReviews" s WHERE s."SessionId" IS NOT NULL""",
        MaterialActivitySource.Flashcards => """SELECT s."Id" FROM "FlashcardReviews" s WHERE s."Rating" <> 0""",
        MaterialActivitySource.Words => """SELECT s."Id" FROM "DictionaryEntries" s WHERE TRUE""",
        MaterialActivitySource.Notes => """SELECT s."Id" FROM "Notes" s WHERE TRUE""",
        MaterialActivitySource.Essays => """SELECT s."Id" FROM "Notes" s WHERE s."Type" = 4 AND s."EssayReview" IS NOT NULL""",
        MaterialActivitySource.Completions => """SELECT s."Id" FROM "Materials" s WHERE s."Status" = 2""",
        _ => throw new ArgumentOutOfRangeException(nameof(source)),
    };

    // A copy's own words and notes are made at import; later ones are the user's
    private const string NotACopy = """
        ((m."ImportedFromMaterialId" IS NULL AND m."ImportedFromLibraryItemId" IS NULL)
         OR x."CreatedAt" > m."ImportedAt" + interval '1 minute')
        """;

    private static string Insert(MaterialActivitySource source) => source switch
    {
        // Rows added for questions left when a timed attempt ran out are not answers
        MaterialActivitySource.AttemptAnswers => """
            SELECT gen_random_uuid(), x."UserId", a."MaterialId", 0, x."AnsweredAt",
                   jsonb_build_object(
                       'itemId', x."QuestionId", 'correct', x."IsCorrect", 'score', x."Score",
                       'weight', x."Weight", 'rating', x."Rating", 'containerStartedAt', t."StartedAt"),
                   'res:' || x."Id"::text, TRUE, now()
            FROM batch b
            JOIN "Results" x ON x."Id" = b."Id"
            JOIN "Attempts" t ON t."Id" = x."AttemptId"
            JOIN "Assessments" a ON a."Id" = t."AssessmentId"
            WHERE NOT (x."Method" = 0 AND x."UserAnswer" IS NULL AND cardinality(x."UserAnswerOptionIds") = 0)
            """,

        // The state after a review is the next review's "before", or the card as it is now
        MaterialActivitySource.TodayQuestions => """
            SELECT gen_random_uuid(), x."UserId", q."MaterialId", 1, x."ReviewedAt",
                   jsonb_build_object(
                       'itemId', x."QuestionId", 'correct', x."Rating" <> 1, 'score', NULL, 'rating', x."Rating",
                       'stateAfter', COALESCE(nx."PrevState", p."State"),
                       'stabilityAfter', COALESCE(nx."PrevStability", p."Stability"),
                       'containerStartedAt', se."StartedAt"),
                   'qrs:' || x."SessionId"::text || ':' || x."QuestionId"::text, TRUE, now()
            FROM batch b
            JOIN "QuestionReviews" x ON x."Id" = b."Id"
            JOIN "Questions" q ON q."Id" = x."QuestionId"
            LEFT JOIN "QuestionReviewSessions" se ON se."Id" = x."SessionId"
            LEFT JOIN "QuestionProgresses" p ON p."QuestionId" = x."QuestionId"
            LEFT JOIN LATERAL (
                SELECT n."PrevState", n."PrevStability" FROM "QuestionReviews" n
                WHERE n."QuestionId" = x."QuestionId"
                  AND (n."ReviewedAt" > x."ReviewedAt" OR (n."ReviewedAt" = x."ReviewedAt" AND n."Id" > x."Id"))
                ORDER BY n."ReviewedAt", n."Id"
                LIMIT 1) nx ON TRUE
            WHERE x."Rating" <> 0
            """,

        MaterialActivitySource.Flashcards => """
            SELECT gen_random_uuid(), x."UserId", d."MaterialId", 2, x."ReviewedAt",
                   jsonb_build_object(
                       'itemId', x."EntryId", 'correct', x."Rating" IN (3, 4), 'score', NULL, 'rating', x."Rating",
                       'stateAfter', COALESCE(nx."PrevState", p."State"),
                       'stabilityAfter', COALESCE(nx."PrevStability", p."Stability"),
                       'containerStartedAt', se."StartedAt"),
                   'fr:' || x."Id"::text, TRUE, now()
            FROM batch b
            JOIN "FlashcardReviews" x ON x."Id" = b."Id"
            JOIN "DictionaryEntries" e ON e."Id" = x."EntryId"
            JOIN "Dictionaries" d ON d."Id" = e."DictionaryId"
            LEFT JOIN "FlashcardSessions" se ON se."Id" = x."SessionId"
            LEFT JOIN "DictionaryEntryProgresses" p ON p."EntryId" = x."EntryId"
            LEFT JOIN LATERAL (
                SELECT n."PrevState", n."PrevStability" FROM "FlashcardReviews" n
                WHERE n."EntryId" = x."EntryId"
                  AND (n."ReviewedAt" > x."ReviewedAt" OR (n."ReviewedAt" = x."ReviewedAt" AND n."Id" > x."Id"))
                ORDER BY n."ReviewedAt", n."Id"
                LIMIT 1) nx ON TRUE
            """,

        MaterialActivitySource.Words => $"""
            SELECT gen_random_uuid(), d."UserId", d."MaterialId", 3, x."CreatedAt",
                   jsonb_build_object('itemId', x."Id"),
                   'entry:' || x."Id"::text, TRUE, now()
            FROM batch b
            JOIN "DictionaryEntries" x ON x."Id" = b."Id"
            JOIN "Dictionaries" d ON d."Id" = x."DictionaryId"
            JOIN "Materials" m ON m."Id" = d."MaterialId"
            WHERE {NotACopy}
            """,

        MaterialActivitySource.Notes => $"""
            SELECT gen_random_uuid(), x."UserId", x."MaterialId", 4, x."CreatedAt",
                   jsonb_build_object('itemId', x."Id", 'noteType', x."Type"),
                   'note:' || x."Id"::text, TRUE, now()
            FROM batch b
            JOIN "Notes" x ON x."Id" = b."Id"
            JOIN "Materials" m ON m."Id" = x."MaterialId"
            WHERE {NotACopy}
            """,

        // Only the last check of an essay was ever kept; copies of a material carry no checks
        MaterialActivitySource.Essays => """
            SELECT gen_random_uuid(), x."UserId", x."MaterialId", 5, (x."EssayReview" ->> 'checkedAt')::timestamptz,
                   jsonb_build_object(
                       'itemId', x."Id",
                       'score', (x."EssayReview" ->> 'score')::int,
                       'wordCount', (x."EssayReview" ->> 'wordCount')::int,
                       'errors', COALESCE(jsonb_array_length(x."EssayReview" -> 'corrections'), 0),
                       'format', x."EssayReview" ->> 'format'),
                   'essay:' || x."Id"::text || ':' || (x."EssayReview" ->> 'checkedAt'), TRUE, now()
            FROM batch b
            JOIN "Notes" x ON x."Id" = b."Id"
            WHERE x."EssayReview" ->> 'checkedAt' IS NOT NULL
            """,

        // The day it was finished was never stored: the last change of the material stands in for it.
        // Skipped once the material has a recorded status change, which is the real one
        MaterialActivitySource.Completions => """
            SELECT gen_random_uuid(), x."UserId", x."Id", 6, GREATEST(x."UpdatedAt", x."CreatedAt"),
                   jsonb_build_object('from', NULL, 'to', 2),
                   'status-backfill:' || x."Id"::text, TRUE, now()
            FROM batch b
            JOIN "Materials" x ON x."Id" = b."Id"
            WHERE NOT EXISTS (
                SELECT 1 FROM "MaterialActivityEvents" e
                WHERE e."MaterialId" = x."Id" AND e."Type" IN (6, 7))
            """,

        _ => throw new ArgumentOutOfRangeException(nameof(source)),
    };
}
