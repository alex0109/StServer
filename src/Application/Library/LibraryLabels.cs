using Application.Essays;
using Application.Exceptions;
using Application.Languages;

namespace Application.Library;

// What a library material is in, for whom and for which exam: the catalog filters by them, onboarding
// recommends by them and copies' dictionaries take the language
public sealed record LibraryLabels(string? Language, string? Level, string? ExamFormat)
{
    public static readonly LibraryLabels None = new(null, null, null);

    public static readonly string[] Levels = ["A1", "A2", "B1", "B2", "C1", "C2"];

    // Checked and in their stored shape; a published material must have its language
    public static LibraryLabels Check(string? language, string? level, string? examFormat, bool languageRequired)
    {
        language = Blank(language);
        level = Blank(level)?.ToUpperInvariant();
        examFormat = Blank(examFormat);

        if (language is null && languageRequired)
            throw new BadRequestException("Choose the language of the material: a language code, or \"other\"");
        if (language is not null && !LanguageCodes.IsKnown(language))
            throw new BadRequestException("Unknown language: choose one from the list, or \"other\"");
        if (level is not null && !Levels.Contains(level))
            throw new BadRequestException("The level is one of A1, A2, B1, B2, C1, C2");

        string? exam = null;
        if (examFormat is not null)
        {
            if (!Enum.TryParse<EssayExam>(examFormat, ignoreCase: true, out var parsed) || !Enum.IsDefined(parsed))
                throw new BadRequestException("Unknown exam");
            exam = parsed.ToString();
        }

        return new LibraryLabels(language, level, exam);
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
