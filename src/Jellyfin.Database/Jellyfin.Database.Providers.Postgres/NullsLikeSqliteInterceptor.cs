using System;
using System.Data.Common;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Jellyfin.Database.Providers.Postgres;

/// <summary>
/// Makes ORDER BY put empty values first when ascending and last when descending, as SQLite does. PostgreSQL does the
/// opposite, which would put unrated items at the top of a "best rated first" list.
/// </summary>
public sealed class NullsLikeSqliteInterceptor : DbCommandInterceptor
{
    /// <inheritdoc/>
    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        => Rewrite(command, result);

    /// <inheritdoc/>
    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        => ValueTask.FromResult(Rewrite(command, result));

    /// <inheritdoc/>
    public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<object> result)
        => Rewrite(command, result);

    /// <inheritdoc/>
    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<object> result, CancellationToken cancellationToken = default)
        => ValueTask.FromResult(Rewrite(command, result));

    /// <inheritdoc/>
    public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<int> result)
        => Rewrite(command, result);

    /// <inheritdoc/>
    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        => ValueTask.FromResult(Rewrite(command, result));

    /// <summary>
    /// Adds NULLS FIRST / NULLS LAST to every ORDER BY term that has none.
    /// </summary>
    /// <param name="sql">The statement.</param>
    /// <returns>The rewritten statement.</returns>
    public static string Rewrite(string sql)
    {
        const string Marker = "ORDER BY ";
        var at = sql.IndexOf(Marker, StringComparison.Ordinal);
        if (at < 0)
        {
            return sql;
        }

        var result = new StringBuilder(sql.Length + 64);
        var position = 0;
        while (at >= 0)
        {
            var start = at + Marker.Length;
            result.Append(sql, position, start - position);

            // Walk the clause: terms end at a top-level comma; the clause ends at an unmatched ')' or a clause keyword.
            var depth = 0;
            var termStart = start;
            var i = start;
            var clauseEnded = false;
            while (!clauseEnded)
            {
                var atEnd = i >= sql.Length;
                var c = atEnd ? '\0' : sql[i];
                if (!atEnd && (c == '\'' || c == '"'))
                {
                    i = SkipQuoted(sql, i);
                    continue;
                }

                if (!atEnd && c == '(')
                {
                    depth++;
                    i++;
                    continue;
                }

                var closes = !atEnd && c == ')' && depth == 0;
                if (!atEnd && c == ')' && depth > 0)
                {
                    depth--;
                    i++;
                    continue;
                }

                var keyword = !atEnd && depth == 0 && char.IsWhiteSpace(c) && StartsClauseKeyword(sql, i + 1);
                var comma = !atEnd && depth == 0 && c == ',';
                if (atEnd || closes || keyword || comma || c == ';')
                {
                    AppendTerm(result, sql.AsSpan(termStart, i - termStart));
                    if (comma)
                    {
                        result.Append(',');
                        i++;
                        termStart = i;
                        continue;
                    }

                    clauseEnded = true;
                    position = i;
                    continue;
                }

                i++;
            }

            at = sql.IndexOf(Marker, i, StringComparison.Ordinal);
            if (at < 0)
            {
                result.Append(sql, position, sql.Length - position);
                position = sql.Length;
            }
        }

        return result.ToString();
    }

    private static int SkipQuoted(string sql, int start)
    {
        var quote = sql[start];
        var i = start + 1;
        while (i < sql.Length)
        {
            if (sql[i] == quote)
            {
                if (i + 1 < sql.Length && sql[i + 1] == quote)
                {
                    i += 2;
                    continue;
                }

                return i + 1;
            }

            i++;
        }

        return i;
    }

    private static bool StartsClauseKeyword(string sql, int index)
        => sql.AsSpan(index).StartsWith("LIMIT ", StringComparison.Ordinal)
           || sql.AsSpan(index).StartsWith("OFFSET ", StringComparison.Ordinal)
           || sql.AsSpan(index).StartsWith("FETCH ", StringComparison.Ordinal)
           || sql.AsSpan(index).StartsWith("FOR ", StringComparison.Ordinal)
           || sql.AsSpan(index).StartsWith("UNION", StringComparison.Ordinal)
           || sql.AsSpan(index).StartsWith("INTERSECT", StringComparison.Ordinal)
           || sql.AsSpan(index).StartsWith("EXCEPT", StringComparison.Ordinal);

    private static void AppendTerm(StringBuilder result, ReadOnlySpan<char> term)
    {
        var trimmed = term.TrimEnd();
        result.Append(trimmed);
        if (trimmed.Length == 0 || trimmed.EndsWith("NULLS FIRST", StringComparison.Ordinal) || trimmed.EndsWith("NULLS LAST", StringComparison.Ordinal))
        {
            result.Append(term[trimmed.Length..]);
            return;
        }

        result.Append(trimmed.EndsWith(" DESC", StringComparison.Ordinal) ? " NULLS LAST" : " NULLS FIRST");
        result.Append(term[trimmed.Length..]);
    }

    private static InterceptionResult<T> Rewrite<T>(DbCommand command, InterceptionResult<T> result)
    {
        command.CommandText = Rewrite(command.CommandText);
        return result;
    }
}
