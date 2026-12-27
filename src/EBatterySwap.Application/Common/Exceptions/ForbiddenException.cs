namespace EBatterySwap.Application.Common.Exceptions;
public sealed class ForbiddenException() : AppException("This operation is not permitted.", 403, "Forbidden");
