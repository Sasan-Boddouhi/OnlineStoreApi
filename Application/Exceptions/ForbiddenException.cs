namespace Application.Exceptions;

public class ForbiddenException : AppException
{
    public ForbiddenException(string message, string code = "FORBIDDEN")
        : base(message, code, 403)
    {
    }
}