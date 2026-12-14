using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MyFinances.Migrations
{
    /// <inheritdoc />
    public partial class MarkGoalAccounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsForGoal",
                table: "Accounts",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // Accounts the app made for a goal since 3.4: a savings account named after the goal it holds.
            // A savings account the person made and linked to a goal keeps showing in the list.
            migrationBuilder.Sql("""
                UPDATE "Accounts" a SET "IsForGoal" = TRUE
                FROM "SavingsGoals" g
                WHERE g."AccountId" = a."Id" AND g."UserId" = a."UserId"
                  AND a."Type" = 'Savings' AND a."OpeningBalance" = 0
                  AND a."Name" = LEFT(TRIM(g."Name") || ' savings', 80)
                  AND a."CreatedAt" >= '2026-12-14';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsForGoal",
                table: "Accounts");
        }
    }
}
