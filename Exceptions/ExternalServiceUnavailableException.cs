namespace task2.Exceptions;

public class ExternalServiceUnavailableException : AppException
{
    public ExternalServiceUnavailableException(string message) : base(message, 503) { }
}