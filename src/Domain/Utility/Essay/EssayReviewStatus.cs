namespace Domain.Utility.Essay;

public enum EssayReviewStatus
{
    Pending = 0,
    Completed = 1,
    Failed = 2,
    // Not reviewed on purpose, RejectReason says why
    Rejected = 3,
}

// Why a text got no review instead of a review of something that is not an essay
public enum EssayRejectReason
{
    TooShort = 0,
    WrongLanguage = 1,
    NotAnEssay = 2,
}

// The read-aloud recording of a review's corrected text
public enum EssayAudioStatus
{
    Generating = 0,
    Ready = 1,
    Failed = 2,
}

public enum EssayCorrectionSeverity
{
    Minor = 0,
    Major = 1,
}
