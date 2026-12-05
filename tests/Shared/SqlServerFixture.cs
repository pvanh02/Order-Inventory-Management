using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using OrderInventory.Infrastructure.Configuration;
using OrderInventory.Infrastructure.Identity;
using OrderInventory.Infrastructure.Persistence;

namespace OrderInventory.Testing;

public sealed class SqlServerFixture : IAsyncLifetime
{
    private readonly string _databaseName = "OrderInventoryTests_" + Guid.NewGuid().ToString("N");
    private bool _created;
    private string _masterConnectionString = string.Empty;

    public IConfigurationRoot Configuration { get; private set; } = null!;
    public string ConnectionString { get; private set; } = string.Empty;

    public async Task InitializeAsync()
    {
        var external = new ConfigurationBuilder()
            .AddUserSecrets("order-inventory-local")
            .AddEnvironmentVariables()
            .Build();
        var configured = external.GetConnectionString("Database");
        if (string.IsNullOrWhiteSpace(configured))
            throw new InvalidOperationException("SQL tests require ConnectionStrings:Database from user-secrets or environment.");
        var builder = new SqlConnectionStringBuilder(configured) { InitialCatalog = "master" };
        _masterConnectionString = builder.ConnectionString;
        builder.InitialCatalog = _databaseName;
        ConnectionString = builder.ConnectionString;
        Configuration = new ConfigurationBuilder().AddConfiguration(external).AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:Database"] = ConnectionString,
                ["Jwt:Issuer"] = "order-inventory-tests",
                ["Jwt:Audience"] = "order-inventory-tests",
                ["Jwt:SigningKeyBase64"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
                ["Jwt:AccessTokenMinutes"] = "30",
                ["Bootstrap:AdminLogin"] = "bootstrap.admin",
                ["Bootstrap:AdminPassword"] = RandomPassword(),
                ["Bootstrap:StaffLogin"] = "bootstrap.staff",
                ["Bootstrap:StaffPassword"] = RandomPassword()
            }).Build();

        EnsureOwnedDatabaseName();
        await using var connection = new SqlConnection(_masterConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"CREATE DATABASE [{_databaseName}]";
        await command.ExecuteNonQueryAsync();
        _created = true;
        try
        {
            await using var context = CreateContext();
            await context.Database.MigrateAsync();
        }
        catch
        {
            await DisposeAsync();
            throw;
        }
    }

    public OrderInventoryDbContext CreateContext(params IInterceptor[] interceptors)
    {
        var options = new DbContextOptionsBuilder<OrderInventoryDbContext>()
            .UseSqlServer(ConnectionString)
            .AddInterceptors(interceptors)
            .Options;
        return new OrderInventoryDbContext(options);
    }

    public async Task SeedAsync()
    {
        await using var context = CreateContext();
        await new BootstrapSeeder(context, new PasswordService(), TimeProvider.System,
            Options.Create(Configuration.GetSection(BootstrapOptions.SectionName).Get<BootstrapOptions>()!)).SeedAsync();
    }

    public async Task DisposeAsync()
    {
        if (!_created) return;
        EnsureOwnedDatabaseName();
        var builder = new SqlConnectionStringBuilder(ConnectionString);
        if (!string.Equals(builder.InitialCatalog, _databaseName, StringComparison.Ordinal))
            throw new InvalidOperationException("Refusing SQL fixture cleanup: database ownership mismatch.");
        SqlConnection.ClearAllPools();
        await using var connection = new SqlConnection(_masterConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"ALTER DATABASE [{_databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{_databaseName}]";
        await command.ExecuteNonQueryAsync();
        _created = false;
    }

    public static string RandomPassword() => "Aa1!" + Convert.ToHexString(RandomNumberGenerator.GetBytes(24));

    private void EnsureOwnedDatabaseName()
    {
        if (!Regex.IsMatch(_databaseName, "\\AOrderInventoryTests_[0-9a-f]{32}\\z", RegexOptions.CultureInvariant))
            throw new InvalidOperationException("Refusing SQL fixture operation: invalid owned database name.");
    }
}

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class SqlServerCollection : ICollectionFixture<SqlServerFixture>
{
    public const string Name = "SQL Server";
}

