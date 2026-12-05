using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace ClinicBilling.Api.Auth;

internal sealed class StaffDatabaseUnavailableException : Exception;

internal static class StaffDatabase
{
    public static bool HasConnectionString(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString)) return false;
        try { return new SqlConnectionStringBuilder(connectionString).DataSource.Length > 0; }
        catch (ArgumentException) { return false; }
    }

    public static bool IsUnavailable(Exception error)
    {
        while (error is DbUpdateException or InvalidOperationException && error.InnerException is not null)
            error = error.InnerException;
        return error is StaffDatabaseUnavailableException
            || error is SqlException sql && (sql.IsTransient || sql.Number is
                -2 or -1 or 0 or 2 or 20 or 26 or 40 or 53 or 64 or 121 or 233 or 258
                or 4060 or 18456 or 10053 or 10054 or 10060 or 10061 or 11001);
    }
}
