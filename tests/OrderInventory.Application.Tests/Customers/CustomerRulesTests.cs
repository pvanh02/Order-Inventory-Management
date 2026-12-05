using OrderInventory.Domain.Customers;

namespace OrderInventory.Application.Tests.Customers;

public sealed class CustomerRulesTests
{
    [Fact]
    public void Field_limits_accept_boundaries_and_optional_whitespace_becomes_null()
    {
        var customer = Customer.Create(new string('n', 200), new string('1', 32), new string('a', 241) + "@example.test", new string('a', 1000), DateTimeOffset.UnixEpoch);
        Assert.Equal(200, customer.Name.Length);
        Assert.Equal(32, customer.Phone!.Length);
        Assert.Equal(254, customer.Email!.Length);
        Assert.Equal(1000, customer.Address!.Length);
        customer.Update(" Name ", " ", " ", " ");
        Assert.Equal("Name", customer.Name);
        Assert.Null(customer.Phone);
        Assert.Null(customer.Email);
        Assert.Null(customer.Address);
    }

    [Theory]
    [InlineData("name")]
    [InlineData("email-length")]
    [InlineData("email-newline")]
    public void Invalid_field_is_rejected_without_partial_update(string invalid)
    {
        var customer = Customer.Create("Original", null, null, null, DateTimeOffset.UnixEpoch);
        Assert.ThrowsAny<ArgumentException>(() => customer.Update(invalid == "name" ? new string('n', 201) : "Changed", null,
            invalid == "email-length" ? new string('a', 242) + "@example.test" : invalid == "email-newline" ? "a\r\n@example.test" : null, null));
        Assert.Equal("Original", customer.Name);
        Assert.Null(customer.Email);
    }
}
