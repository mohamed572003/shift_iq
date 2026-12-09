using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ShiftIQ.API.Migrations
{
    /// <inheritdoc />
    public partial class AddCompanyOwnerAndAttendanceRules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "geofence_radius_meters",
                table: "Company",
                type: "decimal(10,2)",
                nullable: false,
                defaultValue: 100m);

            migrationBuilder.AddColumn<int>(
                name: "grace_period_minutes",
                table: "Company",
                type: "int",
                nullable: false,
                defaultValue: 15);

            migrationBuilder.AddColumn<decimal>(
                name: "max_gps_accuracy_meters",
                table: "Company",
                type: "decimal(10,2)",
                nullable: false,
                defaultValue: 100m);

            migrationBuilder.AddColumn<int>(
                name: "owner_user_id",
                table: "Company",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Company_owner_user_id",
                table: "Company",
                column: "owner_user_id",
                unique: true,
                filter: "[owner_user_id] IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_Company_User_owner_user_id",
                table: "Company",
                column: "owner_user_id",
                principalTable: "User",
                principalColumn: "user_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Company_User_owner_user_id",
                table: "Company");

            migrationBuilder.DropIndex(
                name: "IX_Company_owner_user_id",
                table: "Company");

            migrationBuilder.DropColumn(
                name: "geofence_radius_meters",
                table: "Company");

            migrationBuilder.DropColumn(
                name: "grace_period_minutes",
                table: "Company");

            migrationBuilder.DropColumn(
                name: "max_gps_accuracy_meters",
                table: "Company");

            migrationBuilder.DropColumn(
                name: "owner_user_id",
                table: "Company");
        }
    }
}
