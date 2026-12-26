namespace ExamRosterSystem.Api.Services;

public abstract class AppException : Exception
{
    protected AppException(string message, string code, int status, object? details = null) : base(message)
    {
        Code = code; Status = status; Details = details;
    }
    public string Code { get; }
    public int Status { get; }
    public object? Details { get; }
}

/// <summary>HTTP 400 - malformed input or reference to a non-existent record.</summary>
public class ValidationFailedException : AppException
{
    public ValidationFailedException(string message, string code = "VALIDATION_ERROR", object? details = null)
        : base(message, code, 400, details) { }
}

/// <summary>HTTP 404.</summary>
public class NotFoundException : AppException
{
    public NotFoundException(string message) : base(message, "NOT_FOUND", 404) { }
}

/// <summary>HTTP 401 - bad credentials.</summary>
public class UnauthorizedException : AppException
{
    public UnauthorizedException(string message) : base(message, "UNAUTHORIZED", 401) { }
}

/// <summary>HTTP 409 - a scheduling rule (capacity, clash, duplicate) blocked the operation.</summary>
public class ConflictException : AppException
{
    public ConflictException(string message, string code = "CONFLICT", object? details = null)
        : base(message, code, 409, details) { }
}
