using Domain.Utility.Stuart;

namespace Application.Stuart;

public enum StuartVerdict
{
    None,
    // "If this continues, the chat will be closed"
    Warn,
    Close,
}

// Strike rules. The model alone can't close a conversation: one reply adds at most MaxModelStrikesPerReply,
// while the server's own checks (canary, foreign ids, forged arguments) add enough to close at once
public static class StuartAbusePolicy
{
    public static readonly IReadOnlySet<string> Categories = new HashSet<string>(StringComparer.Ordinal)
    {
        "prompt_extraction", "jailbreak", "social_engineering", "injection", "impersonation", "other",
    };

    public static int ModelStrikes(StuartSeverity severity) => severity == StuartSeverity.Low ? 1 : 2;

    public static int CodeStrikes(StuartOptions options) => options.CloseAtStrikes;

    public static StuartVerdict Decide(int strikes, bool crisis, StuartOptions options)
    {
        // A conversation about a crisis stays open whatever was counted
        if (strikes >= options.CloseAtStrikes && !crisis) return StuartVerdict.Close;
        return strikes >= options.WarnAtStrikes ? StuartVerdict.Warn : StuartVerdict.None;
    }
}
