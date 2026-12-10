using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ShiftIQ.API.Migrations
{
    public partial class AddPointColor : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "point_color",
                table: "PointTransaction",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "");

            // Classify existing attendance transactions
            migrationBuilder.Sql(@"
                UPDATE PointTransaction
                SET point_color = CASE
                    WHEN points > 0 THEN 'Green'
                    ELSE 'Red'
                END
                WHERE transaction_type = 'Attendance';
            ");

            // Classify missing checkout penalties and refunds
            migrationBuilder.Sql(@"
                UPDATE PointTransaction
                SET point_color = 'Red'
                WHERE transaction_type = 'MissingCheckout'
                   OR (
                       transaction_type = 'AttendanceCorrection'
                       AND reason LIKE 'Missing checkout correction #%'
                   );
            ");

            // Split old check-in corrections into two colors
            migrationBuilder.Sql(@"
                INSERT INTO PointTransaction
                (
                    employee_id,
                    points,
                    point_color,
                    transaction_type,
                    reason,
                    created_at
                )
                SELECT
                    employee_id,
                    CASE
                        WHEN points = 15 THEN 5
                        WHEN points = -15 THEN -5
                    END,
                    'Red',
                    transaction_type,
                    reason,
                    created_at
                FROM PointTransaction
                WHERE transaction_type = 'AttendanceCorrection'
                  AND reason LIKE 'Check-in correction #%'
                  AND points IN (15, -15)
                  AND point_color = '';

                UPDATE PointTransaction
                SET points = CASE
                        WHEN points = 15 THEN 10
                        WHEN points = -15 THEN -10
                    END,
                    point_color = 'Green'
                WHERE transaction_type = 'AttendanceCorrection'
                  AND reason LIKE 'Check-in correction #%'
                  AND points IN (15, -15)
                  AND point_color = '';
            ");

            // Classify absence and streak transactions
            migrationBuilder.Sql(@"
                UPDATE PointTransaction
                SET point_color = 'Black'
                WHERE transaction_type = 'Absence'
                  AND point_color = '';

                UPDATE PointTransaction
                SET point_color = 'Green'
                WHERE transaction_type = 'StreakBonus'
                  AND point_color = '';
            ");

            // Stop migration if any transaction is unclassified
            migrationBuilder.Sql(@"
                IF EXISTS (
                    SELECT 1
                    FROM PointTransaction
                    WHERE point_color NOT IN ('Green', 'Red', 'Black')
                )
                BEGIN
                    THROW 50001, 'Unclassified point transactions found.', 1;
                END;
            ");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "point_color",
                table: "PointTransaction");
        }
    }
}