namespace Domain.Utility.Ai;

// Every paid AI function, quotas are counted per feature
public enum AiFeature
{
    QuestionGeneration = 1,
    DictionaryGeneration = 2,
    AnswerGrading = 3,
    SummaryGeneration = 4,
    MistakeExplanation = 5,
    // One selected word or phrase: translation, transcription and grammar. Short prompt, cheap
    WordLookup = 6,
    // Scores and corrections for one essay note
    EssayReview = 7,
    // Everyday examples for one dictionary word; nothing is saved
    WordExplanation = 8,
    // The script of an audio podcast of a material; the voices are paid separately
    PodcastGeneration = 9,
    // Subtitles of a YouTube video, written by a model that watches the video itself
    VideoTranscript = 10,
    // One essay topic for a language, level and kind of text; nothing is saved
    EssayTopicGeneration = 11,
    // The corrected text of a reviewed essay read aloud; one unit per started 2000 characters. Voices, no model
    EssayReadAloud = 12,
    // One sentence with a dictionary word, or one definition of it, checked. Takes its units from WordExplanation's quota
    WordCheck = 13,
    // A whole new material written from the user's request: notes, questions and a dictionary. Takes its units
    // from SummaryGeneration's quota
    MaterialGeneration = 14,
    // One reply of Stuart, the study companion chat; the conversation itself is never saved
    StuartChat = 15,
    // One short free-writing drill checked: a sentence with a word, with a grammar rule, or about a
    // situation. Takes its units from WordExplanation's quota, like the dictionary's sentence check
    SentenceDrill = 16
}
