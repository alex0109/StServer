namespace Domain.Utility.Onboarding;

// What the learner studies; stored as numbers, new ones only get new numbers
public enum OnboardingSubject
{
    Language = 0,
    // A subject for an exam, like history for the final school exam
    Exam = 1,
    // A school or university subject
    School = 2,
    Programming = 3,
    Other = 4,
}

public enum OnboardingGoal
{
    Exam = 0,
    Work = 1,
    Study = 2,
    Personal = 3,
}
