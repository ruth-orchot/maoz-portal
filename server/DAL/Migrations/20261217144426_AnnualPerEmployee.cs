using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DAL.Migrations
{
    /// <inheritdoc />
    public partial class AnnualPerEmployee : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsManager",
                table: "Users",
                type: "bit",
                nullable: false,
                defaultValue: false);

            // אחראי נהלים הופך לעובד רגיל; מנהל יכול לסמן אותו כמנהל במסך העובדים
            migrationBuilder.Sql("UPDATE Users SET IsManager = 1 WHERE Role = 'Admin'");

            // השנתיים והחד פעמיים מסומנים כנוהל, ומנהל מתקן את הסוג במקרה הצורך
            migrationBuilder.Sql("UPDATE Procedures SET Type = 'Policy' WHERE Type IN ('Annual', 'OneTime')");

            // Cycle היה שנה קלנדרית, ומעכשיו הוא מספר הסבב של העובד בנוהל
            migrationBuilder.Sql("""
                WITH Numbered AS (SELECT Cycle, ROW_NUMBER() OVER (PARTITION BY ProcedureId, UserId ORDER BY Cycle) AS N FROM Assignments)
                UPDATE Numbered SET Cycle = N
                """);

            migrationBuilder.DropColumn(
                name: "Role",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "AnnualDay",
                table: "Procedures");

            migrationBuilder.DropColumn(
                name: "AnnualMonth",
                table: "Procedures");

            migrationBuilder.DropColumn(
                name: "AutoSend",
                table: "Procedures");

            migrationBuilder.DropColumn(
                name: "LastAutoYear",
                table: "Procedures");

            migrationBuilder.DropColumn(
                name: "ScheduleSetOn",
                table: "Procedures");

            migrationBuilder.DropColumn(
                name: "SendToFutureEmployees",
                table: "Procedures");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Role",
                table: "Users",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "");

            migrationBuilder.Sql("UPDATE Users SET Role = CASE WHEN IsManager = 1 THEN 'Admin' ELSE 'Employee' END");
            migrationBuilder.Sql("UPDATE Procedures SET Type = 'OneTime' WHERE Type <> 'NewEmployee'");

            migrationBuilder.DropColumn(
                name: "IsManager",
                table: "Users");

            migrationBuilder.AddColumn<int>(
                name: "AnnualDay",
                table: "Procedures",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AnnualMonth",
                table: "Procedures",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "AutoSend",
                table: "Procedures",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "LastAutoYear",
                table: "Procedures",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ScheduleSetOn",
                table: "Procedures",
                type: "date",
                nullable: false,
                defaultValue: new DateOnly(1, 1, 1));

            migrationBuilder.AddColumn<bool>(
                name: "SendToFutureEmployees",
                table: "Procedures",
                type: "bit",
                nullable: false,
                defaultValue: false);
        }
    }
}
