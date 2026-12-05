using OrderInventory.Application.Abstractions;
using OrderInventory.Application.Common;
using OrderInventory.Application.Customers;
using OrderInventory.Application.Identity;
using OrderInventory.Domain.Customers;
using OrderInventory.Domain.Identity;

namespace OrderInventory.Application.Tests.Customers;

public sealed class CustomerServiceTests
{
    private static readonly Actor Admin = new(1, UserRole.Admin);
    private static readonly Actor Staff = new(2, UserRole.Staff);
    private readonly CustomerStore data = new();
    private CustomerService Service => new(data, TimeProvider.System);

    [Fact]
    public async Task Staff_can_create_read_update_and_list_normalized_customer()
    {
        var created = await Service.CreateAsync(Staff, new("  Nguyễn An  ", " 0900 123 456 ", " an@example.test ", "  Hanoi  "), default);
        Assert.Equal("Nguyễn An", created.Name);
        Assert.Equal("0900 123 456", created.Phone);
        Assert.Equal("an@example.test", created.Email);
        Assert.Equal("Hanoi", created.Address);
        Assert.Equal(created, await Service.GetAsync(Staff, created.Id, default));
        var updated = await Service.UpdateAsync(Staff, created.Id, new("New name", Email: " "), default);
        Assert.Null(updated.Phone);
        Assert.Null(updated.Email);
        Assert.Null(updated.Address);
        var page = await Service.ListAsync(Staff, new() { Search = " name " }, default);
        Assert.Equal("name", data.LastQuery!.Search);
        Assert.Equal(updated.Id, Assert.Single(page.Items).Id);
        Assert.Equal(new[] { CustomerAuditAction.Created, CustomerAuditAction.Updated }, data.History.Select(item => item.Action));
        Assert.All(data.History, item => Assert.Equal(Staff.UserId, item.ActorId));
        Assert.Equal(new[] { "name", "phone", "email", "address" }, data.History[1].ChangedFields.Split(','));
    }

    [Fact]
    public async Task Delete_is_admin_only_idempotent_and_history_remains_readable()
    {
        var created = await Service.CreateAsync(Staff, new("Customer"), default);
        await Assert.ThrowsAsync<ForbiddenException>(() => Service.DeleteAsync(Staff, created.Id, default));
        Assert.False(data.Customer!.IsDeleted);
        await Service.DeleteAsync(Admin, created.Id, default);
        await Service.DeleteAsync(Admin, created.Id, default);
        Assert.True(data.Customer.IsDeleted);
        await Assert.ThrowsAsync<NotFoundException>(() => Service.GetAsync(Admin, created.Id, default));
        await Assert.ThrowsAsync<NotFoundException>(() => Service.UpdateAsync(Admin, created.Id, new("Revive"), default));
        Assert.Empty((await Service.ListAsync(Admin, new(), default)).Items);
        var history = await Service.HistoryAsync(Admin, created.Id, new(), default);
        Assert.Equal(2, history.TotalCount);
        Assert.Equal(CustomerAuditAction.Deleted, data.History[^1].Action);
        Assert.Equal("isDeleted", data.History[^1].ChangedFields);
        await Assert.ThrowsAsync<ForbiddenException>(() => Service.HistoryAsync(Staff, created.Id, new(), default));
    }

    [Fact]
    public async Task Normalized_no_op_update_does_not_append_audit()
    {
        var created = await Service.CreateAsync(Admin, new("Customer", Email: "a@example.test"), default);
        await Service.UpdateAsync(Staff, created.Id, new(" Customer ", " ", " a@example.test ", " "), default);
        Assert.Single(data.History);
    }

    [Theory]
    [InlineData("name")]
    [InlineData("phone")]
    [InlineData("email")]
    [InlineData("address")]
    public async Task Invalid_input_returns_field_validation_before_a_transaction(string field)
    {
        var request = field switch
        {
            "name" => new CustomerRequest(" "),
            "phone" => new("Customer", Phone: new string('1', 33)),
            "email" => new("Customer", Email: "invalid-email"),
            _ => new("Customer", Address: new string('a', 1001))
        };
        var error = await Assert.ThrowsAsync<ValidationException>(() => Service.CreateAsync(Staff, request, default));
        Assert.True(error.Errors.ContainsKey(field));
        Assert.Equal(0, data.Begins);
        Assert.Empty(data.History);
    }

    [Theory]
    [InlineData("page")]
    [InlineData("pageSize")]
    [InlineData("sort")]
    [InlineData("search")]
    public async Task Bad_list_query_never_reaches_store(string invalid)
    {
        var query = invalid switch
        {
            "page" => new CustomerListQuery { Page = 0 },
            "pageSize" => new() { PageSize = 101 },
            "sort" => new() { Sort = "name; DROP TABLE Customers" },
            _ => new() { Search = new string('s', 201) }
        };
        await Assert.ThrowsAsync<ValidationException>(() => Service.ListAsync(Staff, query, default));
        Assert.Null(data.LastQuery);
    }

    [Theory]
    [InlineData(0, 20)]
    [InlineData(1, 0)]
    [InlineData(1, 101)]
    public async Task Invalid_history_paging_is_rejected(int page, int pageSize)
    {
        await Assert.ThrowsAsync<ValidationException>(() => Service.HistoryAsync(Admin, 1, new() { Page = page, PageSize = pageSize }, default));
        Assert.Equal(0, data.HistoryReads);
    }

    [Theory]
    [InlineData(0, UserRole.Admin)]
    [InlineData(1, (UserRole)42)]
    public async Task Invalid_actor_is_rejected_before_data_access(int id, UserRole role)
    {
        await Assert.ThrowsAsync<ForbiddenException>(() => Service.CreateAsync(new(id, role), new("Customer"), default));
        Assert.Equal(0, data.Begins);
    }

    [Theory]
    [InlineData("get")]
    [InlineData("update")]
    [InlineData("delete")]
    [InlineData("history")]
    public async Task Unknown_customer_returns_not_found(string operation)
    {
        await Assert.ThrowsAsync<NotFoundException>(() => operation switch
        {
            "get" => Service.GetAsync(Admin, 42, default),
            "update" => Service.UpdateAsync(Admin, 42, new("Customer"), default),
            "delete" => Service.DeleteAsync(Admin, 42, default),
            _ => Service.HistoryAsync(Admin, 42, new(), default)
        });
        Assert.Equal(0, data.Commits);
        Assert.Empty(data.History);
    }

    [Fact]
    public async Task Audit_failure_does_not_commit_a_created_customer()
    {
        data.FailAuditSave = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => Service.CreateAsync(Staff, new("Customer"), default));
        Assert.Equal(0, data.Commits);
        Assert.Equal(1, data.Disposals);
    }

    private sealed class CustomerStore : ICustomerData
    {
        public Customer? Customer { get; private set; }
        public List<CustomerAuditEntry> History { get; } = [];
        public CustomerListQuery? LastQuery { get; private set; }
        public int Begins { get; private set; }
        public int Commits { get; private set; }
        public int Disposals { get; private set; }
        public int HistoryReads { get; private set; }
        public bool FailAuditSave { get; set; }
        public Task<IUnitOfWorkTransaction> BeginTransactionAsync(CancellationToken cancellationToken)
        { Begins++; return Task.FromResult<IUnitOfWorkTransaction>(new Transaction(this)); }
        public Task<Customer?> FindAsync(int id, bool forUpdate, CancellationToken cancellationToken) =>
            Task.FromResult(Customer?.Id == id ? Customer : null);
        public void Add(Customer customer) { customer.Id = 1; Customer = customer; }
        public void Add(CustomerAuditEntry entry) => History.Add(entry);
        public Task SaveChangesAsync(CancellationToken cancellationToken) => FailAuditSave && History.Count > 0
            ? Task.FromException(new InvalidOperationException("Injected audit failure")) : Task.CompletedTask;
        public Task<PagedResult<CustomerDto>> ListAsync(CustomerListQuery query, CancellationToken cancellationToken)
        {
            LastQuery = query;
            CustomerDto[] items = Customer is { IsDeleted: false } item ? [new(item.Id, item.Name, item.Phone, item.Email, item.Address, item.CreatedAt)] : [];
            return Task.FromResult(new PagedResult<CustomerDto>(items, query.Page, query.PageSize, items.Length));
        }
        public Task<PagedResult<CustomerAuditDto>> HistoryAsync(int customerId, CustomerHistoryQuery query, CancellationToken cancellationToken)
        {
            HistoryReads++;
            var items = History.Select(item => new CustomerAuditDto(item.Id, item.CustomerId, item.ActorId, item.Action.ToString(), item.ChangedFields.Split(','), item.OccurredAt)).ToArray();
            return Task.FromResult(new PagedResult<CustomerAuditDto>(items, query.Page, query.PageSize, items.Length));
        }
        private sealed class Transaction(CustomerStore store) : IUnitOfWorkTransaction
        {
            public Task CommitAsync(CancellationToken cancellationToken) { store.Commits++; return Task.CompletedTask; }
            public ValueTask DisposeAsync() { store.Disposals++; return ValueTask.CompletedTask; }
        }
    }
}
