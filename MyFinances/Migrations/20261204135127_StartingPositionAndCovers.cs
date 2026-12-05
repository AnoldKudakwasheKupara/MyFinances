using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MyFinances.Migrations
{
    /// <summary>
    /// Phase 4, the rest (sections 4.18 and 4.19): the ledger start date,
    /// "already saved" on goals, the amount put into an investment,
    /// drawdowns (what covered an overspend), and the kind of each income
    /// with its lowest usual amount and the new frequencies.
    /// </summary>
    public partial class StartingPositionAndCovers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateOnly>(
                name: "LedgerStartDate",
                table: "UserSettings",
                type: "date",
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "Frequency",
                table: "PlanIncomes",
                type: "character varying(12)",
                maxLength: 12,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(10)",
                oldMaxLength: 10);

            migrationBuilder.AddColumn<string>(
                name: "Kind",
                table: "PlanIncomes",
                type: "character varying(12)",
                maxLength: 12,
                nullable: false,
                defaultValue: "Other");

            // Incomes already in a plan: from an employer is a job, the rest "Other".
            // How sure each one is stays exactly as it was.
            migrationBuilder.Sql(@"
                UPDATE ""PlanIncomes"" AS i
                SET ""Kind"" = 'Job'
                FROM ""Counterparties"" AS c
                WHERE c.""Id"" = i.""CounterpartyId"" AND c.""Kind"" = 'Employer';");

            migrationBuilder.AddColumn<decimal>(
                name: "LowestUsualAmount",
                table: "PlanIncomes",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "AmountPutIn",
                table: "Holdings",
                type: "numeric(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsOpening",
                table: "GoalContributions",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "Drawdowns",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UserId = table.Column<int>(type: "integer", nullable: false),
                    TransactionId = table.Column<int>(type: "integer", nullable: false),
                    Source = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    CycleStart = table.Column<DateOnly>(type: "date", nullable: false),
                    LineKey = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    LineName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    GoalId = table.Column<int>(type: "integer", nullable: true),
                    GoalContributionId = table.Column<int>(type: "integer", nullable: true),
                    AdjustmentId = table.Column<int>(type: "integer", nullable: true),
                    FromLine = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    NextCycleStart = table.Column<DateOnly>(type: "date", nullable: true),
                    Reason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    RepaidOn = table.Column<DateOnly>(type: "date", nullable: true),
                    RepaidContributionId = table.Column<int>(type: "integer", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Drawdowns", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Drawdowns_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Drawdowns_GoalContributions_GoalContributionId",
                        column: x => x.GoalContributionId,
                        principalTable: "GoalContributions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Drawdowns_GoalContributions_RepaidContributionId",
                        column: x => x.RepaidContributionId,
                        principalTable: "GoalContributions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_Drawdowns_PlanAdjustments_AdjustmentId",
                        column: x => x.AdjustmentId,
                        principalTable: "PlanAdjustments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_Drawdowns_SavingsGoals_GoalId",
                        column: x => x.GoalId,
                        principalTable: "SavingsGoals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Drawdowns_Transactions_TransactionId",
                        column: x => x.TransactionId,
                        principalTable: "Transactions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Drawdowns_AdjustmentId",
                table: "Drawdowns",
                column: "AdjustmentId");

            migrationBuilder.CreateIndex(
                name: "IX_Drawdowns_GoalContributionId",
                table: "Drawdowns",
                column: "GoalContributionId");

            migrationBuilder.CreateIndex(
                name: "IX_Drawdowns_GoalId",
                table: "Drawdowns",
                column: "GoalId");

            migrationBuilder.CreateIndex(
                name: "IX_Drawdowns_RepaidContributionId",
                table: "Drawdowns",
                column: "RepaidContributionId");

            migrationBuilder.CreateIndex(
                name: "IX_Drawdowns_TransactionId",
                table: "Drawdowns",
                column: "TransactionId");

            migrationBuilder.CreateIndex(
                name: "IX_Drawdowns_UserId_CycleStart",
                table: "Drawdowns",
                columns: new[] { "UserId", "CycleStart" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Drawdowns");

            migrationBuilder.DropColumn(
                name: "LedgerStartDate",
                table: "UserSettings");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "PlanIncomes");

            migrationBuilder.DropColumn(
                name: "LowestUsualAmount",
                table: "PlanIncomes");

            migrationBuilder.DropColumn(
                name: "AmountPutIn",
                table: "Holdings");

            migrationBuilder.DropColumn(
                name: "IsOpening",
                table: "GoalContributions");

            migrationBuilder.AlterColumn<string>(
                name: "Frequency",
                table: "PlanIncomes",
                type: "character varying(10)",
                maxLength: 10,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(12)",
                oldMaxLength: 12);
        }
    }
}
