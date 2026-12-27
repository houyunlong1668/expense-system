using System;
using Microsoft.EntityFrameworkCore.Migrations;
using MySql.EntityFrameworkCore.Metadata;

#nullable disable

namespace ExpenseApi.Migrations
{
    /// <inheritdoc />
    public partial class HardenWorkflowFoundation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 注意 MySQL InnoDB 外键约束：ClaimId 上的外键依赖以 ClaimId 为最左列的索引。
            // 必须先创建新索引（含 ClaimId 前缀），再删除旧索引，否则 MySQL 报错 needed in a foreign key constraint。

            migrationBuilder.AddColumn<string>(
                name: "BudgetMonth",
                table: "ExpenseClaims",
                type: "varchar(7)",
                maxLength: 7,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CurrentApproverRole",
                table: "ExpenseClaims",
                type: "varchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RuleGroupId",
                table: "ExpenseClaims",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Version",
                table: "ExpenseClaims",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "ClaimApprovalSteps",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    ClaimId = table.Column<int>(type: "int", nullable: false),
                    Round = table.Column<int>(type: "int", nullable: false),
                    StepNo = table.Column<int>(type: "int", nullable: false),
                    ApproverRole = table.Column<string>(type: "varchar(30)", maxLength: 30, nullable: false),
                    NodeStatus = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    ActedBy = table.Column<int>(type: "int", nullable: true),
                    ActedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClaimApprovalSteps", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ClaimApprovalSteps_ExpenseClaims_ClaimId",
                        column: x => x.ClaimId,
                        principalTable: "ExpenseClaims",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseClaims_DepartmentId_BudgetMonth_Status",
                table: "ExpenseClaims",
                columns: new[] { "DepartmentId", "BudgetMonth", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_ExpenseClaims_Status_CurrentApproverRole",
                table: "ExpenseClaims",
                columns: new[] { "Status", "CurrentApproverRole" });

            migrationBuilder.CreateIndex(
                name: "IX_ApprovalRecords_ClaimId_Round_StepNo",
                table: "ApprovalRecords",
                columns: new[] { "ClaimId", "Round", "StepNo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ClaimApprovalSteps_ClaimId_Round_StepNo",
                table: "ClaimApprovalSteps",
                columns: new[] { "ClaimId", "Round", "StepNo" },
                unique: true);

            // 新索引 IX_ApprovalRecords_ClaimId_Round_StepNo 已能支撑 ClaimId 外键，现在可安全删除旧索引
            migrationBuilder.DropIndex(
                name: "IX_ApprovalRecords_ClaimId_Round",
                table: "ApprovalRecords");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // 回滚同样先恢复含 ClaimId 前缀的旧索引，再删除新索引，保证 MySQL 外键始终有可用索引
            migrationBuilder.CreateIndex(
                name: "IX_ApprovalRecords_ClaimId_Round",
                table: "ApprovalRecords",
                columns: new[] { "ClaimId", "Round" });

            migrationBuilder.DropTable(
                name: "ClaimApprovalSteps");

            migrationBuilder.DropIndex(
                name: "IX_ExpenseClaims_DepartmentId_BudgetMonth_Status",
                table: "ExpenseClaims");

            migrationBuilder.DropIndex(
                name: "IX_ExpenseClaims_Status_CurrentApproverRole",
                table: "ExpenseClaims");

            migrationBuilder.DropIndex(
                name: "IX_ApprovalRecords_ClaimId_Round_StepNo",
                table: "ApprovalRecords");

            migrationBuilder.DropColumn(
                name: "BudgetMonth",
                table: "ExpenseClaims");

            migrationBuilder.DropColumn(
                name: "CurrentApproverRole",
                table: "ExpenseClaims");

            migrationBuilder.DropColumn(
                name: "RuleGroupId",
                table: "ExpenseClaims");

            migrationBuilder.DropColumn(
                name: "Version",
                table: "ExpenseClaims");
        }
    }
}
