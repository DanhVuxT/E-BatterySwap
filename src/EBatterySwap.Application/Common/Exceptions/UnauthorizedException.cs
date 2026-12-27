namespace EBatterySwap.Application.Common.Exceptions;
public sealed class UnauthorizedException() : AppException("Invalid credentials or inactive account.", 401, "Unauthorized");
