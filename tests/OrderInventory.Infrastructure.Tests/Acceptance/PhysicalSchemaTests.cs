using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using OrderInventory.Testing;

namespace OrderInventory.Infrastructure.Tests.Acceptance;

[Collection(SqlServerCollection.Name)]
public sealed class PhysicalSchemaTests(SqlServerFixture sql)
{
    [Fact]
    public async Task Readme_physical_erd_columns_types_and_keys_match_migrated_SQL_schema()
    {
        var root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../../"));
        var readme=await File.ReadAllTextAsync(Path.Combine(root,"README.md"));
        var erd=Regex.Match(readme,@"```mermaid\s*erDiagram(?<body>[\s\S]*?)```").Groups["body"].Value;
        Assert.NotEmpty(erd);
        var tables=new Dictionary<string,Dictionary<string,string>>(StringComparer.Ordinal);
        foreach(Match block in Regex.Matches(erd,@"(?m)^\s*(\w+)\s*\{([^}]+)\}"))
            tables[block.Groups[1].Value]=Regex.Matches(block.Groups[2].Value,@"(?m)^\s*(\w+)\s+(\w+)")
                .ToDictionary(m=>m.Groups[2].Value,m=>m.Groups[1].Value);
        await using var c=sql.CreateContext();await c.Database.OpenConnectionAsync();
        await using var command=c.Database.GetDbConnection().CreateCommand();
        command.CommandText="SELECT TABLE_NAME,COLUMN_NAME,DATA_TYPE FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA='dbo' AND TABLE_NAME<>'__EFMigrationsHistory' ORDER BY TABLE_NAME,ORDINAL_POSITION";
        var live=new Dictionary<string,Dictionary<string,string>>(StringComparer.Ordinal);
        await using(var reader=await command.ExecuteReaderAsync())
            while(await reader.ReadAsync())
            {var table=reader.GetString(0);if(!live.ContainsKey(table))live[table]=new();live[table][reader.GetString(1)]=reader.GetString(2)=="timestamp"?"rowversion":reader.GetString(2);}
        Assert.Equal(live.Keys.Order(),tables.Keys.Order());
        foreach(var table in live)
        {Assert.Equal(table.Value.Keys.Order(),tables[table.Key].Keys.Order());foreach(var col in table.Value)Assert.Equal(col.Value,tables[table.Key][col.Key]);}
        command.CommandText="SELECT COUNT(*) FROM sys.foreign_keys WHERE delete_referential_action<>0";
        Assert.Equal(0,Convert.ToInt32(await command.ExecuteScalarAsync()));
        command.CommandText="SELECT COUNT(*) FROM sys.columns c JOIN sys.tables t ON c.object_id=t.object_id WHERE (t.name='Orders' AND c.name='Total' OR t.name='OrderLines' AND c.name IN ('UnitPriceSnapshot','LineTotal') OR t.name='Products' AND c.name='UnitPrice') AND c.precision=18 AND c.scale=0";
        Assert.Equal(4,Convert.ToInt32(await command.ExecuteScalarAsync()));
        command.CommandText="SELECT COUNT(*) FROM sys.indexes WHERE name IN ('IX_Orders_CompletedAt','IX_InventoryMovements_OrderLineId_Type') AND has_filter=1";
        Assert.Equal(2,Convert.ToInt32(await command.ExecuteScalarAsync()));
    }
}
