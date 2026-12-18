namespace Application.Exceptions;

// Stuart can't take this request right now. Codes: expired (404), busy, turns, cooldown, blocked, disabled (409)
public class StuartRefusedException : Exception
{
    public const string Expired = "expired";
    public const string Busy = "busy";
    public const string Turns = "turns";
    public const string Cooldown = "cooldown";
    public const string Blocked = "blocked";
    public const string Disabled = "disabled";

    public StuartRefusedException(string code, DateTime? until = null)
        : base($"Stuart refused the request: {code}")
    {
        Code = code;
        Until = until;
    }

    public string Code { get; }
    public DateTime? Until { get; }
}
