using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OrderInventory.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RevenueIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_Orders_CompletedAt",
                table: "Orders",
                column: "CompletedAt",
                filter: "[Status] = 2 AND [CompletedAt] IS NOT NULL")
                .Annotation("SqlServer:Include", new[] { "Total" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Orders_CompletedAt",
                table: "Orders");
        }
    }
}
