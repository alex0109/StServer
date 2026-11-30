namespace Domain.Utility.Essay;

// Where the essay stands, kept on the essay so lists can filter by it. Set only by the essay services
public enum EssayStatus
{
    // The current draft can still be edited and has no review
    Draft = 0,
    // A review of the latest draft is being written
    InReview = 1,
    // The latest submitted draft has a review
    Reviewed = 2,
}
