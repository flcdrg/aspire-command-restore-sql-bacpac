using Microsoft.Data.SqlClient;

namespace flcdrg.Aspire.Hosting.SqlServer.Commands.Bacpac.Internal;

internal static class RestoreHelpers
{
    public static string QuoteIdentifier(string name) => $"[{name.Replace("]", "]]", StringComparison.Ordinal)}]";

    public static string MasterConnectionString(string connectionString) =>
        new SqlConnectionStringBuilder(connectionString)
        {
            InitialCatalog = "master",
            Pooling = false
        }.ConnectionString;
}
