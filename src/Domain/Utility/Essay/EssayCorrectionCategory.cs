namespace Domain.Utility.Essay;

// Kind of a marked mistake. Stored by name in old reviews (JSON) and by number in corrections: only ever appended
public enum EssayCorrectionCategory
{
    Grammar,
    Vocabulary,
    Spelling,
    Punctuation,
    Style,
    WordOrder,
}
