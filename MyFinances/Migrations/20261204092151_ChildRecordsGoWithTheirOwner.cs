using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MyFinances.Migrations
{
    /// <inheritdoc />
    public partial class ChildRecordsGoWithTheirOwner : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_BillPayments_AspNetUsers_UserId",
                table: "BillPayments");

            migrationBuilder.DropForeignKey(
                name: "FK_DebtPayments_AspNetUsers_UserId",
                table: "DebtPayments");

            migrationBuilder.DropForeignKey(
                name: "FK_GoalContributions_AspNetUsers_UserId",
                table: "GoalContributions");

            migrationBuilder.DropForeignKey(
                name: "FK_HoldingValuations_AspNetUsers_UserId",
                table: "HoldingValuations");

            migrationBuilder.AddForeignKey(
                name: "FK_BillPayments_AspNetUsers_UserId",
                table: "BillPayments",
                column: "UserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_DebtPayments_AspNetUsers_UserId",
                table: "DebtPayments",
                column: "UserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_GoalContributions_AspNetUsers_UserId",
                table: "GoalContributions",
                column: "UserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_HoldingValuations_AspNetUsers_UserId",
                table: "HoldingValuations",
                column: "UserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_BillPayments_AspNetUsers_UserId",
                table: "BillPayments");

            migrationBuilder.DropForeignKey(
                name: "FK_DebtPayments_AspNetUsers_UserId",
                table: "DebtPayments");

            migrationBuilder.DropForeignKey(
                name: "FK_GoalContributions_AspNetUsers_UserId",
                table: "GoalContributions");

            migrationBuilder.DropForeignKey(
                name: "FK_HoldingValuations_AspNetUsers_UserId",
                table: "HoldingValuations");

            migrationBuilder.AddForeignKey(
                name: "FK_BillPayments_AspNetUsers_UserId",
                table: "BillPayments",
                column: "UserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_DebtPayments_AspNetUsers_UserId",
                table: "DebtPayments",
                column: "UserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_GoalContributions_AspNetUsers_UserId",
                table: "GoalContributions",
                column: "UserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_HoldingValuations_AspNetUsers_UserId",
                table: "HoldingValuations",
                column: "UserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id");
        }
    }
}
