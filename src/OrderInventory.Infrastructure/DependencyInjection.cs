using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OrderInventory.Application.Abstractions;
using OrderInventory.Application.Identity;
using OrderInventory.Application.Seeding;
using OrderInventory.Application.Catalog;
using OrderInventory.Application.Inventory;
using OrderInventory.Application.Customers;
using OrderInventory.Application.Orders;
using OrderInventory.Infrastructure.Configuration;
using OrderInventory.Infrastructure.Coordination;
using StackExchange.Redis;
using OrderInventory.Infrastructure.Identity;
using OrderInventory.Infrastructure.Persistence;

namespace OrderInventory.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var connection = configuration.GetConnectionString("Database");
        if (string.IsNullOrWhiteSpace(connection))
            throw new InvalidOperationException("ConnectionStrings:Database is required.");
        services.AddDbContext<OrderInventoryDbContext>(options => options.UseSqlServer(connection));
        services.AddOptions<JwtOptions>().Bind(configuration.GetSection(JwtOptions.SectionName))
            .Validate(JwtOptions.IsValid, "JWT configuration is invalid.").ValidateOnStart();
        services.AddOptions<BootstrapOptions>().Bind(configuration.GetSection(BootstrapOptions.SectionName));
        services.TryAddSingleton(TimeProvider.System);
        AddCoordination(services, configuration);
        services.AddScoped<IUserStore, EfUserStore>();
        services.AddScoped<ISeedHistoryStore, EfSeedHistoryStore>();
        services.AddSingleton<IPasswordService, PasswordService>();
        services.AddScoped<ITokenIssuer, JwtTokenIssuer>();
        services.TryAddSingleton(configuration.GetSection(LoginThrottleOptions.SectionName).Get<LoginThrottleOptions>() ?? new LoginThrottleOptions());
        services.AddScoped<LoginThrottle>();
        services.AddScoped<AuthenticationService>();
        services.AddScoped<AccountStateCache>();
        services.AddScoped<UserAdministrationService>();
        services.AddScoped<BootstrapSeeder>();
        services.AddScoped<BootstrapSeedService>();
        services.AddScoped<ICatalogData, EfCatalogData>();
        services.AddScoped<IInventoryWriter, EfInventoryWriter>();
        services.AddScoped<IInventoryData, EfInventoryData>();
        services.AddScoped<CatalogService>();
        services.AddScoped<InventoryService>();
        services.AddScoped<CatalogSeedService>();
        services.AddScoped<ICustomerData, EfCustomerData>();
        services.AddScoped<CustomerService>();
        services.AddScoped<IOrderData, EfOrderData>();
        services.AddScoped<IOutbox, EfOutbox>();
        services.AddScoped<OrderService>();
        services.AddScoped<IRevenueQuery, OrderInventory.Infrastructure.Reporting.SqlRevenueQuery>();
        services.AddScoped<OrderInventory.Application.Reporting.RevenueReadService>();
        services.AddScoped<OrderSeedService>();
        services.AddScoped<RevenueSeedService>();
        return services;
    }

    // Redis when configured; otherwise a single-process fallback with the same contracts.
    private static void AddCoordination(IServiceCollection services, IConfiguration configuration)
    {
        var redis = configuration.GetConnectionString("Redis");
        if (string.IsNullOrWhiteSpace(redis))
        {
            services.TryAddSingleton<MemoryCoordination>();
        }
        else
        {
            var options = ConfigurationOptions.Parse(redis);
            options.AbortOnConnectFail = false; // start and keep serving while Redis is unavailable
            options.ConnectTimeout = 2000;
            options.SyncTimeout = options.AsyncTimeout = 1000;
            services.TryAddSingleton<IConnectionMultiplexer>(_ => ConnectionMultiplexer.Connect(options));
            services.TryAddSingleton(new CoordinationOptions { KeyPrefix = configuration["Redis:KeyPrefix"] ?? "oi:" });
            services.TryAddSingleton<RedisCoordination>();
        }
        Func<IServiceProvider, object> resolve = string.IsNullOrWhiteSpace(redis)
            ? provider => provider.GetRequiredService<MemoryCoordination>()
            : provider => provider.GetRequiredService<RedisCoordination>();
        // Caching:Enabled=false leaves IAppCache unregistered, so services read SQL directly (kill switch and benchmark baseline).
        if (configuration.GetValue("Caching:Enabled", true))
            services.TryAddSingleton<IAppCache>(provider => (IAppCache)resolve(provider));
        services.TryAddSingleton<IRequestLock>(provider => (IRequestLock)resolve(provider));
        services.TryAddSingleton<IAttemptCounter>(provider => (IAttemptCounter)resolve(provider));
    }
}
