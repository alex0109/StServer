namespace Application.Exceptions;

// Something only paid plans include, like sending a material to the library: the client offers the upgrade
public class PlanRequiredException : ForbiddenException
{
    public const string Code = "plan_required";

    public PlanRequiredException(string message)
        : base(message)
    {
    }
}
