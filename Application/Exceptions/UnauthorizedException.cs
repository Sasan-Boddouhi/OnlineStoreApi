namespace Application.Exceptions;

public class UnauthorizedException : AppException
{
    public UnauthorizedException(string message, string code = "UNAUTHORIZED")
        : base(message, code, 401)
    {
    }
}