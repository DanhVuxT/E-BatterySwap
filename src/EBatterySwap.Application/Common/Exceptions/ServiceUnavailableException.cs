namespace EBatterySwap.Application.Common.Exceptions;
public sealed class ServiceUnavailableException(Exception innerException)
    : AppException("The authentication data store is unavailable. Please retry later.", 503, "Service unavailable", innerException);
