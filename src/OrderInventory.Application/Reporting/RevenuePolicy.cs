using OrderInventory.Application.Common;
using OrderInventory.Application.Identity;
using OrderInventory.Domain.Identity;

namespace OrderInventory.Application.Reporting;

public static class RevenuePolicy
{
    public const string Zone = "Asia/Ho_Chi_Minh (UTC+07:00)";
    public const decimal MaximumAggregate = 9999999999999999999999999999m;
    public static (DateTimeOffset From, DateTimeOffset To) Range(Actor actor, DateOnly from, DateOnly to)
    {
        if (actor.UserId <= 0 || actor.Role != UserRole.Admin) throw new ForbiddenException();
        // The lower bound also keeps the UTC conversion inside the representable date range.
        if (from.Year < 2 || to.Year > 9998 || to <= from || to.DayNumber - from.DayNumber > 366)
            throw new ValidationException(new Dictionary<string, string[]> { ["range"] = ["Supply fromDate < toDate, at most 366 days, within years 2..9998."] });
        return (new(from.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(7)), new(to.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(7)));
    }
    public static void Money(decimal amount)
    {
        if (amount < 0 || amount > MaximumAggregate) throw new ConflictException("report_overflow", "The report exceeds the supported 28-digit whole VND aggregate.");
    }
}
