using Jellyfin.Database.Providers.Postgres;
using Xunit;

namespace Jellyfin.Server.Implementations.Tests.Postgres;

public class NullsLikeSqliteInterceptorTests
{
    [Theory]
    [InlineData("SELECT 1 FROM t ORDER BY a", "SELECT 1 FROM t ORDER BY a NULLS FIRST")]
    [InlineData("SELECT 1 FROM t ORDER BY a DESC, b LIMIT 5", "SELECT 1 FROM t ORDER BY a DESC NULLS LAST, b NULLS FIRST LIMIT 5")]
    [InlineData("SELECT * FROM (SELECT x FROM t ORDER BY lower(x, 'a,b') DESC) AS s ORDER BY s.x", "SELECT * FROM (SELECT x FROM t ORDER BY lower(x, 'a,b') DESC NULLS LAST) AS s ORDER BY s.x NULLS FIRST")]
    [InlineData("SELECT row_number() OVER (ORDER BY a DESC, b) FROM t", "SELECT row_number() OVER (ORDER BY a DESC NULLS LAST, b NULLS FIRST) FROM t")]
    [InlineData("SELECT 1 FROM t ORDER BY a NULLS LAST", "SELECT 1 FROM t ORDER BY a NULLS LAST")]
    [InlineData("SELECT 1 FROM t", "SELECT 1 FROM t")]
    public void Rewrite_AddsSqliteNullOrder(string input, string expected)
        => Assert.Equal(expected, NullsLikeSqliteInterceptor.Rewrite(input));
}
