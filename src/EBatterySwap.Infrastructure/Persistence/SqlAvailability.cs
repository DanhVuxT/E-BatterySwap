using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Storage;

namespace EBatterySwap.Infrastructure.Persistence;

internal static class SqlAvailability
{
    public static bool IsUnavailable(Exception exception)
    {
        if (exception is RetryLimitExceededException && exception.InnerException is not null)
            return IsUnavailable(exception.InnerException);
        // Connectivity, timeout and service availability; do not mask bad SQL/schema as transient outages.
        return exception is SqlException sql && sql.Number is
            -2 or 0 or 20 or 53 or 64 or 233 or 1205 or 4060 or 10928 or 10929 or
            10053 or 10054 or 10060 or 11001 or 40197 or 40501 or 40613;
    }
}
