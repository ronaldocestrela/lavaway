using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CarWashSaaS.Tenants.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddStoreOperatingHours : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "StoreOperatingHours",
                schema: "tenants",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DayOfWeek = table.Column<int>(type: "int", nullable: false),
                    IsOpen = table.Column<bool>(type: "bit", nullable: false),
                    MorningStart = table.Column<TimeOnly>(type: "time", nullable: true),
                    MorningEnd = table.Column<TimeOnly>(type: "time", nullable: true),
                    AfternoonStart = table.Column<TimeOnly>(type: "time", nullable: true),
                    AfternoonEnd = table.Column<TimeOnly>(type: "time", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StoreOperatingHours", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_StoreOperatingHours_TenantId_DayOfWeek",
                schema: "tenants",
                table: "StoreOperatingHours",
                columns: new[] { "TenantId", "DayOfWeek" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "StoreOperatingHours",
                schema: "tenants");
        }
    }
}
