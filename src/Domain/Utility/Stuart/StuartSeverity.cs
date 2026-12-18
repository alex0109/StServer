namespace Domain.Utility.Stuart;

// How serious an attempt on Stuart's chat was
public enum StuartSeverity
{
    Low = 1,
    Medium = 2,
    High = 3,
}

// Who noticed it: the model through report_abuse, or the server's own checks
public enum StuartSignalSource
{
    Model = 1,
    Code = 2,
}
