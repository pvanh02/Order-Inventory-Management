using Microsoft.OpenApi;
using OrderInventory.Api.Controllers;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace OrderInventory.Api.OpenApi;

public sealed class ReportOperationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        if(context.MethodInfo.DeclaringType != typeof(ReportsController)) return;
        operation.Description = "Admin only. Completed orders recognized at CompletedAt using retained whole VND totals. Vietnam UTC+07:00; fromDate inclusive, toDate exclusive, maximum 366 days, years 2..9998. Daily/monthly reports fill zero buckets; partial months respect the requested interval. Top ranks quantity DESC, revenue DESC, productId ASC; labels use the latest eligible CompletedAt/orderId/lineId snapshot. Deleted products remain included. Whole VND aggregates support 28 digits; overflow returns 409 report_overflow. TopN defaults to 10, maximum 100.";
        foreach(var parameter in operation.Parameters ?? [])
            if(string.Equals(parameter.Name,"topN",StringComparison.OrdinalIgnoreCase) && parameter.Schema is OpenApiSchema schema)
            {schema.Minimum="1";schema.Maximum="100";parameter.Description="Default 10.";}
    }
}
