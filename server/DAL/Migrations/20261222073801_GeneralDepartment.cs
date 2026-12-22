using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DAL.Migrations
{
    /// <inheritdoc />
    public partial class GeneralDepartment : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsGeneral",
                table: "Topics",
                type: "bit",
                nullable: false,
                defaultValue: false);

            // מחלקה קיימת בשם "כללי" הופכת למחלקה של כולם. אם אין כזו, היא נוצרת עם המספר 00, או עם המספר הפנוי הגבוה ביותר
            migrationBuilder.Sql("""
                UPDATE Topics SET IsGeneral = 1, IsActive = 1
                WHERE Id = (SELECT TOP 1 Id FROM Topics WHERE ParentId IS NULL AND LTRIM(RTRIM(Name)) = N'כללי' ORDER BY IsActive DESC, Id);
                """);
            migrationBuilder.Sql("""
                WITH Digits AS (SELECT n FROM (VALUES (0),(1),(2),(3),(4),(5),(6),(7),(8),(9)) d(n)),
                Codes AS (SELECT RIGHT('0' + CAST(a.n * 10 + b.n AS varchar(2)), 2) AS Code FROM Digits a CROSS JOIN Digits b)
                INSERT INTO Topics (ParentId, Level, Name, Code, IsActive, IsGeneral)
                SELECT TOP 1 NULL, 1, N'כללי', c.Code, 1, 1 FROM Codes c
                WHERE NOT EXISTS (SELECT 1 FROM Topics WHERE IsGeneral = 1)
                    AND NOT EXISTS (SELECT 1 FROM Topics t WHERE t.ParentId IS NULL AND t.Code = c.Code)
                ORDER BY CASE WHEN c.Code = '00' THEN 0 ELSE 1 END, c.Code DESC;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsGeneral",
                table: "Topics");
        }
    }
}
