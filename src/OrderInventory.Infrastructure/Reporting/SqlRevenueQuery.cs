using System.Data;
using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using OrderInventory.Application.Abstractions;
using OrderInventory.Application.Common;
using OrderInventory.Application.Reporting;
using OrderInventory.Infrastructure.Persistence;

namespace OrderInventory.Infrastructure.Reporting;

public sealed class SqlRevenueQuery(OrderInventoryDbContext context) : IRevenueQuery
{
    public async Task<IReadOnlyList<RevenueBucket>> BucketsAsync(DateTimeOffset from, DateTimeOffset to, bool monthly, CancellationToken ct)
    {
        var period = monthly
            ? "DATEFROMPARTS(YEAR(SWITCHOFFSET([CompletedAt], '+07:00')), MONTH(SWITCHOFFSET([CompletedAt], '+07:00')), 1)"
            : "CONVERT(date, SWITCHOFFSET([CompletedAt], '+07:00'))";
        var sql = $"SELECT {period} AS Period, COUNT_BIG(*) AS OrderCount, SUM(CONVERT(decimal(38,0),[Total])) AS Revenue FROM [Orders] WHERE [Status]=2 AND [CompletedAt]>=@from AND [CompletedAt]<@to GROUP BY {period} ORDER BY Period;";
        return await ReadAsync(sql, from, to, null, r => new RevenueBucket(DateOnly.FromDateTime(r.GetDateTime(0)), r.GetInt64(1), r.GetDecimal(2)), ct);
    }
    public Task<IReadOnlyList<TopProduct>> TopAsync(DateTimeOffset from, DateTimeOffset to, int topN, CancellationToken ct) =>
        ReadAsync("""
            WITH Eligible AS (
                SELECT l.ProductId,l.SkuSnapshot,l.NameSnapshot,l.Quantity,l.LineTotal,o.CompletedAt,o.Id AS OrderId,l.Id AS LineId
                FROM Orders o INNER JOIN OrderLines l ON l.OrderId=o.Id
                WHERE o.Status=2 AND o.CompletedAt>=@from AND o.CompletedAt<@to
            ), Totals AS (
                SELECT ProductId,SUM(CONVERT(bigint,Quantity)) AS Quantity,SUM(CONVERT(decimal(38,0),LineTotal)) AS Revenue
                FROM Eligible GROUP BY ProductId
            ), Labels AS (
                SELECT ProductId,SkuSnapshot,NameSnapshot,ROW_NUMBER() OVER(PARTITION BY ProductId ORDER BY CompletedAt DESC,OrderId DESC,LineId DESC) AS rn
                FROM Eligible
            )
            SELECT TOP (@topN) t.ProductId,l.SkuSnapshot,l.NameSnapshot,t.Quantity,t.Revenue
            FROM Totals t INNER JOIN Labels l ON l.ProductId=t.ProductId AND l.rn=1
            ORDER BY t.Quantity DESC,t.Revenue DESC,t.ProductId ASC;
            """, from, to, topN, r => new TopProduct(r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetInt64(3), r.GetDecimal(4)), ct);

    private async Task<IReadOnlyList<T>> ReadAsync<T>(string sql, DateTimeOffset from, DateTimeOffset to, int? topN, Func<DbDataReader,T> map, CancellationToken ct)
    {
        var connection = context.Database.GetDbConnection(); var opened = connection.State != ConnectionState.Open;
        if (opened) await context.Database.OpenConnectionAsync(ct);
        try
        {
            await using var command = connection.CreateCommand(); command.CommandText = sql; command.CommandTimeout = 30;
            command.Parameters.Add(new SqlParameter("@from", SqlDbType.DateTimeOffset) { Value = from });
            command.Parameters.Add(new SqlParameter("@to", SqlDbType.DateTimeOffset) { Value = to });
            if (topN.HasValue) command.Parameters.Add(new SqlParameter("@topN", SqlDbType.Int) { Value = topN.Value });
            await using var reader = await command.ExecuteReaderAsync(ct); List<T> rows = [];
            while (await reader.ReadAsync(ct)) rows.Add(map(reader));
            return rows;
        }
        catch (Exception error) when (error is OverflowException or System.Data.SqlTypes.SqlTruncateException || error is SqlException { Number: 8115 })
        { throw new ConflictException("report_overflow", "The report aggregate exceeds the supported numeric range."); }
        finally { if (opened) await context.Database.CloseConnectionAsync(); }
    }
}
