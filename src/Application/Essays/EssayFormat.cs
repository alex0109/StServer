namespace Application.Essays;

// Language exams an essay can be written and checked for. Without one the general check is used
public enum EssayExam
{
    // Deutsch-Test für Zuwanderer: one test for A2-B1, its writing part is a letter
    Dtz,
    // Norskprøve A1-B2: short messages and e-mails, texts on familiar topics, argumentative texts
    Norskprove,
    // IELTS General Training writing: Task 1 a letter, Task 2 an essay
    Ielts,
    // Deutsch-Test für den Beruf B2 (telc): the German B2 exam after the integration course, work e-mails
    Dtb,
    // Goethe-Zertifikat B1-C1: a forum post or essay and an e-mail or letter
    Goethe,
}

public enum EssayKind
{
    Essay,
    Letter,
}

// The exam, the level aimed at and the kind of text, stored on the note as "Ielts/B2/Letter".
// Only the formats the exams really have exist
public sealed record EssayFormat(EssayExam Exam, string Level, EssayKind Kind)
{
    public const int MaxCodeLength = 32;

    private static readonly Dictionary<EssayExam, (string[] Levels, EssayKind[] Kinds)> Allowed = new()
    {
        [EssayExam.Dtz] = (["A2", "B1"], [EssayKind.Letter]),
        [EssayExam.Dtb] = (["B2"], [EssayKind.Letter]),
        [EssayExam.Norskprove] = (["A1", "A2", "B1", "B2"], [EssayKind.Essay, EssayKind.Letter]),
        [EssayExam.Ielts] = (["B1", "B2"], [EssayKind.Essay, EssayKind.Letter]),
        [EssayExam.Goethe] = (["B1", "B2", "C1"], [EssayKind.Essay, EssayKind.Letter]),
    };

    // What the exam expects of one text of this kind, as its public descriptions give it: minutes and a minimum of
    // words, null where the exam sets none
    public (int? Minutes, int? MinWords) Facts => (Exam, Kind, Level) switch
    {
        (EssayExam.Dtz, _, _) => (30, null),
        (EssayExam.Dtb, _, _) => (30, null),
        (EssayExam.Norskprove, EssayKind.Letter, "B1" or "B2") => (null, 80),
        (EssayExam.Norskprove, EssayKind.Essay, not "A1") => (null, 80),
        (EssayExam.Norskprove, _, _) => (null, null),
        (EssayExam.Ielts, EssayKind.Letter, _) => (20, 150),
        (EssayExam.Ielts, _, _) => (40, 250),
        (EssayExam.Goethe, EssayKind.Letter, "B1") => (20, 80),
        (EssayExam.Goethe, EssayKind.Essay, "B1") => (25, 80),
        (EssayExam.Goethe, EssayKind.Letter, "B2") => (25, 100),
        (EssayExam.Goethe, EssayKind.Essay, "B2") => (50, 150),
        (EssayExam.Goethe, EssayKind.Letter, _) => (15, 120),
        (EssayExam.Goethe, _, _) => (65, 230),
        _ => (null, null),
    };

    // The exam's own name, never translated
    public string ExamName => Exam switch
    {
        EssayExam.Dtz => "Deutsch-Test für Zuwanderer (DTZ)",
        EssayExam.Dtb => "Deutsch-Test für den Beruf B2 (DTB)",
        EssayExam.Norskprove => "Norskprøve",
        EssayExam.Goethe => $"Goethe-Zertifikat {Level}",
        _ => "IELTS General Training",
    };

    // The language an exam is written in, as an essay language code
    public string Language => Exam switch
    {
        EssayExam.Dtz or EssayExam.Dtb or EssayExam.Goethe => "de",
        EssayExam.Norskprove => "nb",
        _ => "en-GB",
    };

    public string Code => $"{Exam}/{Level}/{Kind}";

    public override string ToString() => Code;

    public static bool TryParse(string? code, out EssayFormat? format)
    {
        format = null;
        var parts = code?.Trim().Split('/');
        if (parts is not { Length: 3 }) return false;

        if (!Enum.TryParse<EssayExam>(parts[0], ignoreCase: false, out var exam) || !Enum.IsDefined(exam)) return false;
        if (!Enum.TryParse<EssayKind>(parts[2], ignoreCase: false, out var kind) || !Enum.IsDefined(kind)) return false;

        var (levels, kinds) = Allowed[exam];
        if (!levels.Contains(parts[1]) || !kinds.Contains(kind)) return false;

        format = new EssayFormat(exam, parts[1], kind);
        return true;
    }

    // A stored code that no longer parses is a general essay
    public static EssayFormat? FromCode(string? code) => TryParse(code, out var format) ? format : null;
}
