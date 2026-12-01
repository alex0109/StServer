namespace Application.Exceptions;

// The user may see the thing but not do this to it, e.g. change a library row in a locked copy
public class ForbiddenException : Exception
{
    public ForbiddenException(string message)
        : base(message)
    {
    }
}
