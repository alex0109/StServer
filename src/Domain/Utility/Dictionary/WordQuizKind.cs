namespace Domain.Utility.Dictionary;

// What a quick check after a forgotten word asks
public enum WordQuizKind
{
    Translation,
    Synonym,
    // The other way round: the translation is shown, the word is picked. Asked when the card showed
    // the translation first
    Term,
}
