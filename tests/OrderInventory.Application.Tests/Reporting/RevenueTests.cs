using OrderInventory.Application.Abstractions;
using OrderInventory.Application.Common;
using OrderInventory.Application.Identity;
using OrderInventory.Application.Reporting;
using OrderInventory.Domain.Identity;

namespace OrderInventory.Application.Tests.Reporting;

public sealed class RevenueTests
{
    private static readonly Actor Admin = new(1,UserRole.Admin);
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public async Task Staff_is_rejected_before_query(int route)
    {
        var fake=new Query();var service=new RevenueReadService(fake);var staff=new Actor(2,UserRole.Staff);
        if(route==2)await Assert.ThrowsAsync<ForbiddenException>(()=>service.TopAsync(staff,new(new(2026,1,1),new(2026,1,2)),default));
        else await Assert.ThrowsAsync<ForbiddenException>(()=>service.RevenueAsync(staff,new(new(2026,1,1),new(2026,1,2)),route==1,default));
        Assert.Equal(0,fake.Calls);
    }
    [Theory]
    [InlineData(0)] [InlineData(-1)] [InlineData(367)]
    public void Invalid_range(int days)=>Assert.Throws<ValidationException>(()=>RevenuePolicy.Range(Admin,new(2026,1,1),new DateOnly(2026,1,1).AddDays(days)));
    [Theory]
    [InlineData(0)] [InlineData(101)]
    public async Task Top_bounds_are_checked(int top)
    {var fake=new Query();await Assert.ThrowsAsync<ValidationException>(()=>new RevenueReadService(fake).TopAsync(Admin,new(new(2026,1,1),new(2026,1,2),top),default));Assert.Equal(0,fake.Calls);}
    [Fact]
    public async Task Zero_buckets_partial_months_and_UTC_range_are_explicit()
    {
        var fake=new Query();var service=new RevenueReadService(fake);
        var daily=await service.RevenueAsync(Admin,new(new(2026,1,31),new(2026,2,3)),false,default);
        Assert.Equal(3,daily.Items.Count);Assert.All(daily.Items,x=>Assert.Equal(0,x.Revenue));
        Assert.Equal(new DateTimeOffset(2026,1,30,17,0,0,TimeSpan.Zero),fake.From.ToUniversalTime());
        var monthly=await service.RevenueAsync(Admin,new(new(2026,1,31),new(2026,2,3)),true,default);
        Assert.Equal(new[]{new DateOnly(2026,1,1),new DateOnly(2026,2,1)},monthly.Items.Select(x=>x.Period));
    }
    [Fact]
    public async Task Report_overflow_is_explicit()
    {
        var fake=new Query{Rows=[new(new(2026,1,1),1,RevenuePolicy.MaximumAggregate),new(new(2026,1,2),1,1)]};
        Assert.Equal("report_overflow",(await Assert.ThrowsAsync<ConflictException>(()=>new RevenueReadService(fake).RevenueAsync(Admin,new(new(2026,1,1),new(2026,1,3)),false,default))).Code);
    }
    private sealed class Query:IRevenueQuery
    {
        public int Calls;public DateTimeOffset From;public IReadOnlyList<RevenueBucket> Rows=[];
        public Task<IReadOnlyList<RevenueBucket>> BucketsAsync(DateTimeOffset from,DateTimeOffset to,bool monthly,CancellationToken ct){Calls++;From=from;return Task.FromResult(Rows);}
        public Task<IReadOnlyList<TopProduct>> TopAsync(DateTimeOffset from,DateTimeOffset to,int topN,CancellationToken ct){Calls++;return Task.FromResult<IReadOnlyList<TopProduct>>([]);}
    }
}
