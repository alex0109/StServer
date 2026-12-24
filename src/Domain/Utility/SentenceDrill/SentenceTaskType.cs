namespace Domain.Utility.SentenceDrill;

// What a sentence drill asks for. The task is issued without AI; only the check costs a unit
public enum SentenceTaskType
{
    // Write a sentence using one of the words the learner is studying
    Word = 0,
    // Write sentences that apply one grammar rule from the taxonomy
    Rule = 1,
    // Write a few sentences about an everyday situation
    Situation = 2,
}
