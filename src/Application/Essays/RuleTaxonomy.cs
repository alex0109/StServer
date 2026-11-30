namespace Application.Essays;

// A fixed list of grammar and usage rules per language. The model must pick a code from it for every correction, so
// the same mistake gets the same code in every essay and recurring mistakes can be counted. Codes are only ever
// added; a new version is a new Version string, stored with each review
public static class RuleTaxonomy
{
    public const string Version = "rules-1";
    public const string Other = "other";

    public sealed record Rule(string Code, string Description);

    private static readonly Rule[] German =
    [
        new("de.word-order.verb-second", "finite verb in second position in a main clause, also after a fronted adverb or clause"),
        new("de.word-order.subordinate-clause", "finite verb at the end of a subordinate clause (weil, dass, wenn, ob, obwohl, relative clauses)"),
        new("de.word-order.separable-verb", "separable prefix at the end of the clause"),
        new("de.word-order.infinitive-end", "infinitive or participle at the end of the clause with modal or auxiliary verbs"),
        new("de.word-order.middle-field", "order of objects, time, manner and place, position of nicht"),
        new("de.case.accusative", "accusative after verbs and for direct objects"),
        new("de.case.dative", "dative after verbs and for indirect objects"),
        new("de.case.genitive", "genitive forms"),
        new("de.case.preposition", "case after a preposition, including two-way prepositions"),
        new("de.article.gender", "gender of a noun shown by its article (der, die, das)"),
        new("de.article.use", "missing, extra or wrong kind of article (definite, indefinite, none)"),
        new("de.adjective.ending", "adjective endings"),
        new("de.verb.conjugation", "verb form for the subject"),
        new("de.verb.tense", "choice and forms of tenses (Perfekt, Präteritum, Futur)"),
        new("de.verb.auxiliary", "haben or sein in the Perfekt"),
        new("de.verb.konjunktiv", "Konjunktiv II for polite requests, wishes and unreal conditions"),
        new("de.verb.passive", "passive forms"),
        new("de.noun.plural", "plural forms of nouns"),
        new("de.noun.capitalization", "capital letters of nouns and of Sie"),
        new("de.pronoun", "personal, reflexive and relative pronouns"),
        new("de.preposition.choice", "which preposition is used"),
        new("de.connector", "conjunctions and linking words and what they do to the clause"),
        new("de.punctuation.comma", "commas, especially before subordinate clauses and infinitive clauses"),
        new("de.spelling", "spelling of words, ß and ss, umlauts"),
        new("de.register", "du or Sie, salutation and closing, formality for the reader"),
        new("de.vocabulary.word-choice", "a word that does not mean what is intended or does not fit"),
        new("de.vocabulary.collocation", "words that do not go together naturally"),
    ];

    private static readonly Rule[] Norwegian =
    [
        new("nb.word-order.v2", "verb in second position in a main clause, also after a fronted adverb or clause"),
        new("nb.word-order.subordinate-adverb", "position of ikke and other adverbs before the verb in a subordinate clause"),
        new("nb.word-order.question", "word order in questions"),
        new("nb.noun.gender", "gender of a noun (en, ei, et)"),
        new("nb.noun.definite", "definite and indefinite forms of nouns"),
        new("nb.noun.double-definite", "double definiteness with adjectives (den store bilen)"),
        new("nb.noun.plural", "plural forms of nouns"),
        new("nb.adjective.agreement", "adjective agreement in gender, number and definiteness"),
        new("nb.verb.tense", "choice and forms of tenses"),
        new("nb.verb.present", "present tense forms"),
        new("nb.verb.infinitive", "infinitive with or without å"),
        new("nb.verb.modal", "modal verbs and the verb after them"),
        new("nb.verb.passive", "passive forms (bli + participle, -s passive)"),
        new("nb.pronoun.reflexive", "reflexive possessives sin, si, sitt, sine and reflexive pronouns"),
        new("nb.pronoun.form", "subject and object forms of pronouns"),
        new("nb.preposition.choice", "which preposition is used"),
        new("nb.connector", "conjunctions and linking words"),
        new("nb.punctuation.comma", "commas"),
        new("nb.spelling", "spelling of words"),
        new("nb.spelling.compound", "compound words written apart or together"),
        new("nb.register", "formality for the reader, greeting and closing"),
        new("nb.vocabulary.word-choice", "a word that does not mean what is intended or does not fit"),
        new("nb.vocabulary.collocation", "words that do not go together naturally"),
    ];

    private static readonly Rule[] English =
    [
        new("en.article.usage", "a, an, the or no article"),
        new("en.verb.tense", "choice of tense, including present perfect and past simple"),
        new("en.verb.agreement", "subject-verb agreement"),
        new("en.verb.form", "gerund or infinitive, participles and other verb forms"),
        new("en.verb.modal", "modal verbs"),
        new("en.verb.passive", "passive forms"),
        new("en.verb.conditional", "conditional sentences"),
        new("en.word-order.question", "word order in questions and indirect questions"),
        new("en.word-order.adverb", "position of adverbs and other word order"),
        new("en.noun.countable", "countable and uncountable nouns, much and many"),
        new("en.noun.plural", "plural forms of nouns"),
        new("en.pronoun", "pronouns and what they refer to"),
        new("en.comparison", "comparatives and superlatives"),
        new("en.preposition.choice", "which preposition is used"),
        new("en.connector", "linking words and cohesive devices"),
        new("en.sentence.run-on", "sentences joined without proper punctuation or a conjunction"),
        new("en.sentence.fragment", "incomplete sentences"),
        new("en.punctuation.comma", "commas"),
        new("en.punctuation.apostrophe", "apostrophes"),
        new("en.capitalization", "capital letters"),
        new("en.spelling", "spelling of words"),
        new("en.register", "formality for the reader, opening and closing of letters"),
        new("en.vocabulary.word-choice", "a word that does not mean what is intended or does not fit"),
        new("en.vocabulary.collocation", "words that do not go together naturally"),
    ];

    private static readonly Rule[] General =
    [
        new("gen.agreement", "agreement of subject and verb, or of nouns and adjectives"),
        new("gen.verb.tense", "choice and forms of tenses"),
        new("gen.verb.form", "other verb forms"),
        new("gen.word-order", "word order"),
        new("gen.article", "articles"),
        new("gen.gender", "grammatical gender"),
        new("gen.case", "case endings"),
        new("gen.preposition", "which preposition is used"),
        new("gen.pronoun", "pronouns"),
        new("gen.connector", "conjunctions and linking words"),
        new("gen.sentence-structure", "incomplete or run-on sentences"),
        new("gen.punctuation", "punctuation"),
        new("gen.capitalization", "capital letters"),
        new("gen.spelling", "spelling of words"),
        new("gen.register", "formality for the reader"),
        new("gen.vocabulary.word-choice", "a word that does not mean what is intended or does not fit"),
        new("gen.vocabulary.collocation", "words that do not go together naturally"),
    ];

    // The rules for an essay language code; languages without their own list use the general one
    public static IReadOnlyList<Rule> For(string? language) => language switch
    {
        "de" => German,
        "nb" => Norwegian,
        "en-GB" => English,
        _ => General,
    };

    public static IReadOnlyList<string> Codes(string? language) => [.. For(language).Select(x => x.Code), Other];

    // A code outside the list of the language never aggregates, so it becomes "other"
    public static string Normalize(string? language, string? code)
    {
        var trimmed = code?.Trim().ToLowerInvariant();
        return trimmed is not null && For(language).Any(x => x.Code == trimmed) ? trimmed : Other;
    }
}
