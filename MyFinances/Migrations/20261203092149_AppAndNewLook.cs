using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MyFinances.Migrations
{
    /// <inheritdoc />
    public partial class AppAndNewLook : Migration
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

            migrationBuilder.DropForeignKey(
                name: "FK_Transactions_AspNetUsers_UserId",
                table: "Transactions");

            migrationBuilder.DropForeignKey(
                name: "FK_Transactions_BillPayments_BillPaymentId",
                table: "Transactions");

            migrationBuilder.DropForeignKey(
                name: "FK_Transactions_DebtPayments_DebtPaymentId",
                table: "Transactions");

            migrationBuilder.DropForeignKey(
                name: "FK_Transactions_Debts_DebtId",
                table: "Transactions");

            migrationBuilder.DropForeignKey(
                name: "FK_Transactions_GoalContributions_GoalContributionId",
                table: "Transactions");

            migrationBuilder.AddColumn<Guid>(
                name: "ClientId",
                table: "Transactions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ClientId",
                table: "Accounts",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ApiRequests",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UserId = table.Column<int>(type: "integer", nullable: false),
                    Key = table.Column<Guid>(type: "uuid", nullable: false),
                    Method = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    Path = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    StatusCode = table.Column<int>(type: "integer", nullable: false),
                    Body = table.Column<string>(type: "text", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApiRequests", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ApiRequests_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Transactions_UserId_ClientId",
                table: "Transactions",
                columns: new[] { "UserId", "ClientId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Accounts_UserId_ClientId",
                table: "Accounts",
                columns: new[] { "UserId", "ClientId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ApiRequests_CreatedAt",
                table: "ApiRequests",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_ApiRequests_UserId_Key",
                table: "ApiRequests",
                columns: new[] { "UserId", "Key" },
                unique: true);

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

            migrationBuilder.AddForeignKey(
                name: "FK_Transactions_AspNetUsers_UserId",
                table: "Transactions",
                column: "UserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_Transactions_BillPayments_BillPaymentId",
                table: "Transactions",
                column: "BillPaymentId",
                principalTable: "BillPayments",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_Transactions_DebtPayments_DebtPaymentId",
                table: "Transactions",
                column: "DebtPaymentId",
                principalTable: "DebtPayments",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_Transactions_Debts_DebtId",
                table: "Transactions",
                column: "DebtId",
                principalTable: "Debts",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_Transactions_GoalContributions_GoalContributionId",
                table: "Transactions",
                column: "GoalContributionId",
                principalTable: "GoalContributions",
                principalColumn: "Id");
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

            migrationBuilder.DropForeignKey(
                name: "FK_Transactions_AspNetUsers_UserId",
                table: "Transactions");

            migrationBuilder.DropForeignKey(
                name: "FK_Transactions_BillPayments_BillPaymentId",
                table: "Transactions");

            migrationBuilder.DropForeignKey(
                name: "FK_Transactions_DebtPayments_DebtPaymentId",
                table: "Transactions");

            migrationBuilder.DropForeignKey(
                name: "FK_Transactions_Debts_DebtId",
                table: "Transactions");

            migrationBuilder.DropForeignKey(
                name: "FK_Transactions_GoalContributions_GoalContributionId",
                table: "Transactions");

            migrationBuilder.DropTable(
                name: "ApiRequests");

            migrationBuilder.DropIndex(
                name: "IX_Transactions_UserId_ClientId",
                table: "Transactions");

            migrationBuilder.DropIndex(
                name: "IX_Accounts_UserId_ClientId",
                table: "Accounts");

            migrationBuilder.DropColumn(
                name: "ClientId",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "ClientId",
                table: "Accounts");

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

            migrationBuilder.AddForeignKey(
                name: "FK_Transactions_AspNetUsers_UserId",
                table: "Transactions",
                column: "UserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Transactions_BillPayments_BillPaymentId",
                table: "Transactions",
                column: "BillPaymentId",
                principalTable: "BillPayments",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Transactions_DebtPayments_DebtPaymentId",
                table: "Transactions",
                column: "DebtPaymentId",
                principalTable: "DebtPayments",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Transactions_Debts_DebtId",
                table: "Transactions",
                column: "DebtId",
                principalTable: "Debts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Transactions_GoalContributions_GoalContributionId",
                table: "Transactions",
                column: "GoalContributionId",
                principalTable: "GoalContributions",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
