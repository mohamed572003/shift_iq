using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ShiftIQ.API.Migrations
{
    /// <inheritdoc />
    public partial class AddCompanyWorkingDays : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "working_days_mask",
                table: "Company",
                type: "int",
                nullable: false,
                defaultValue: 31);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "working_days_mask",
                table: "Company");
        }
    }
}
