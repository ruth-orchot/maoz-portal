using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DAL.Migrations
{
    /// <inheritdoc />
    public partial class DepartmentsFromTopics : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "DepartmentId",
                table: "Users",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ProcedureDepartments",
                columns: table => new
                {
                    ProcedureId = table.Column<int>(type: "int", nullable: false),
                    DepartmentId = table.Column<int>(type: "int", nullable: false),
                    AllEmployees = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProcedureDepartments", x => new { x.ProcedureId, x.DepartmentId });
                    table.ForeignKey(
                        name: "FK_ProcedureDepartments_Procedures_ProcedureId",
                        column: x => x.ProcedureId,
                        principalTable: "Procedures",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ProcedureDepartments_Topics_DepartmentId",
                        column: x => x.DepartmentId,
                        principalTable: "Topics",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProcedureRecipients",
                columns: table => new
                {
                    ProcedureId = table.Column<int>(type: "int", nullable: false),
                    RecipientsId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProcedureRecipients", x => new { x.ProcedureId, x.RecipientsId });
                    table.ForeignKey(
                        name: "FK_ProcedureRecipients_Procedures_ProcedureId",
                        column: x => x.ProcedureId,
                        principalTable: "Procedures",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ProcedureRecipients_Users_RecipientsId",
                        column: x => x.RecipientsId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Users_DepartmentId",
                table: "Users",
                column: "DepartmentId");

            migrationBuilder.CreateIndex(
                name: "IX_ProcedureDepartments_DepartmentId",
                table: "ProcedureDepartments",
                column: "DepartmentId");

            migrationBuilder.CreateIndex(
                name: "IX_ProcedureRecipients_RecipientsId",
                table: "ProcedureRecipients",
                column: "RecipientsId");

            migrationBuilder.AddForeignKey(
                name: "FK_Users_Topics_DepartmentId",
                table: "Users",
                column: "DepartmentId",
                principalTable: "Topics",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            // מעבירים את הסיווגים הקיימים למחלקות (נושאים ברמה 1) לפי השם. סיווג שבשימוש ואין מחלקה בשם שלו נוסף כמחלקה, עם המספר המוביל הפנוי הבא
            migrationBuilder.Sql("""
                INSERT INTO Topics (ParentId, Level, Name, Code, IsActive)
                SELECT NULL, 1, n.Name, RIGHT('0' + CAST(m.MaxCode + ROW_NUMBER() OVER (ORDER BY n.Id) AS varchar(10)), 2), n.IsActive
                FROM (SELECT c.Id, LEFT(LTRIM(RTRIM(c.Name)), 30) AS Name, c.IsActive FROM Classifications c
                      WHERE (EXISTS (SELECT 1 FROM Users u WHERE u.ClassificationId = c.Id) OR EXISTS (SELECT 1 FROM ProcedureAudience a WHERE a.AudienceId = c.Id))
                        AND NOT EXISTS (SELECT 1 FROM Topics t WHERE t.ParentId IS NULL AND t.Name = LEFT(LTRIM(RTRIM(c.Name)), 30))) n
                CROSS JOIN (SELECT ISNULL(MAX(TRY_CAST(Code AS int)), 0) AS MaxCode FROM Topics WHERE ParentId IS NULL) m;
                """);
            migrationBuilder.Sql("""
                UPDATE u SET DepartmentId = (SELECT MIN(t.Id) FROM Topics t WHERE t.ParentId IS NULL AND t.Name = LEFT(LTRIM(RTRIM(c.Name)), 30))
                FROM Users u JOIN Classifications c ON c.Id = u.ClassificationId;
                """);
            migrationBuilder.Sql("""
                INSERT INTO ProcedureDepartments (ProcedureId, DepartmentId, AllEmployees)
                SELECT DISTINCT a.ProcedureId, (SELECT MIN(t.Id) FROM Topics t WHERE t.ParentId IS NULL AND t.Name = LEFT(LTRIM(RTRIM(c.Name)), 30)), 1
                FROM ProcedureAudience a JOIN Classifications c ON c.Id = a.AudienceId;
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_Users_Classifications_ClassificationId",
                table: "Users");

            migrationBuilder.DropTable(
                name: "ProcedureAudience");

            migrationBuilder.DropTable(
                name: "Classifications");

            migrationBuilder.DropIndex(
                name: "IX_Users_ClassificationId",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "ClassificationId",
                table: "Users");

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Users_Topics_DepartmentId",
                table: "Users");

            migrationBuilder.DropTable(
                name: "ProcedureDepartments");

            migrationBuilder.DropTable(
                name: "ProcedureRecipients");

            migrationBuilder.DropIndex(
                name: "IX_Users_DepartmentId",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "DepartmentId",
                table: "Users");

            migrationBuilder.AddColumn<int>(
                name: "ClassificationId",
                table: "Users",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "Classifications",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Classifications", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ProcedureAudience",
                columns: table => new
                {
                    AudienceId = table.Column<int>(type: "int", nullable: false),
                    ProcedureId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProcedureAudience", x => new { x.AudienceId, x.ProcedureId });
                    table.ForeignKey(
                        name: "FK_ProcedureAudience_Classifications_AudienceId",
                        column: x => x.AudienceId,
                        principalTable: "Classifications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ProcedureAudience_Procedures_ProcedureId",
                        column: x => x.ProcedureId,
                        principalTable: "Procedures",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Users_ClassificationId",
                table: "Users",
                column: "ClassificationId");

            migrationBuilder.CreateIndex(
                name: "IX_Classifications_Name",
                table: "Classifications",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProcedureAudience_ProcedureId",
                table: "ProcedureAudience",
                column: "ProcedureId");

            migrationBuilder.AddForeignKey(
                name: "FK_Users_Classifications_ClassificationId",
                table: "Users",
                column: "ClassificationId",
                principalTable: "Classifications",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
