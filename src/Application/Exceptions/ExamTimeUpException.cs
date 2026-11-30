namespace Application.Exceptions;

// Exam mode with locking: the time of the draft is up and it can't be changed any more
public class ExamTimeUpException : ConflictException
{
    public const string Code = "exam_time_up";

    public ExamTimeUpException()
        : base("The time of this exam draft is up")
    {
    }
}
