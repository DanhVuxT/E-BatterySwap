namespace EBatterySwap.Application.Common.Exceptions;

/// <summary>Base type for expected application errors with a safe HTTP response.</summary>
public abstract class AppException(string message, int statusCode, string title, Exception? innerException = null)
    : Exception(message, innerException)
{
    public int StatusCode { get; } = statusCode;
    public string Title { get; } = title;
}
