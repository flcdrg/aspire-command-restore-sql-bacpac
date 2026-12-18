using flcdrg.Aspire.Hosting.SqlServer.Commands.Bacpac.Internal;
using Microsoft.Data.SqlClient;
using Xunit;

namespace flcdrg.Aspire.Hosting.SqlServer.Commands.Bacpac.Tests;

public class RestoreHelpersTests
{
    [Theory]
    [InlineData("sales", "[sales]")]
    [InlineData("a]b; DROP DATABASE master--", "[a]]b; DROP DATABASE master--]")]
    [InlineData("]", "[]]]")]
    public void QuoteIdentifierEscapesClosingBrackets(string name, string expected) =>
        Assert.Equal(expected, RestoreHelpers.QuoteIdentifier(name));

    [Theory]
    [InlineData("Server=localhost;Database=products;User ID=sa;Password=secret;TrustServerCertificate=True")]
    [InlineData("Server=example;Integrated Security=True")]
    public void MasterConnectionStringChangesDatabaseAndDisablesPooling(string input)
    {
        var original = new SqlConnectionStringBuilder(input);
        var actual = new SqlConnectionStringBuilder(RestoreHelpers.MasterConnectionString(input));
        Assert.Equal("master", actual.InitialCatalog);
        Assert.False(actual.Pooling);
        Assert.Equal(original.DataSource, actual.DataSource);
        Assert.Equal(original.UserID, actual.UserID);
        Assert.Equal(original.Password, actual.Password);
        Assert.Equal(original.IntegratedSecurity, actual.IntegratedSecurity);
        Assert.Equal(original.TrustServerCertificate, actual.TrustServerCertificate);
    }
}
