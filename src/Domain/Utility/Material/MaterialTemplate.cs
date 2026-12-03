namespace Domain.Utility.Material;

// What a material made from scratch starts with. Stored nowhere: it is applied once, at creation
public enum MaterialTemplate
{
    None,
    // The whole-material test: every level, 30 minutes
    Test,
    // A note with "Main points / Terms / Questions"
    LectureNotes,
    // A note for the first chapter
    BookChapter,
    // A dictionary for the course's words
    CourseDictionary,
    // A note for planning an answer
    TopicPlan,
}

// Where the learner lands right after creating it
public enum MaterialFirstScreen
{
    Text,
    VideoLink,
    CreateQuestion,
    Questions,
    Note,
    Dictionary,
}
