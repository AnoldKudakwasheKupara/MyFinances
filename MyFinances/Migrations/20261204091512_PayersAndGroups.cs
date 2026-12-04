using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MyFinances.Migrations
{
    /// <inheritdoc />
    public partial class PayersAndGroups : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CounterpartyId",
                table: "Transactions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CounterpartyId",
                table: "Debts",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Group",
                table: "Categories",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Counterparties",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UserId = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    NormalizedName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Relationship = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    Notes = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Counterparties", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Counterparties_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Transactions_CounterpartyId",
                table: "Transactions",
                column: "CounterpartyId");

            migrationBuilder.CreateIndex(
                name: "IX_Transactions_UserId_CounterpartyId",
                table: "Transactions",
                columns: new[] { "UserId", "CounterpartyId" });

            migrationBuilder.CreateIndex(
                name: "IX_Debts_CounterpartyId",
                table: "Debts",
                column: "CounterpartyId");

            migrationBuilder.CreateIndex(
                name: "IX_Counterparties_UserId_NormalizedName",
                table: "Counterparties",
                columns: new[] { "UserId", "NormalizedName" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Debts_Counterparties_CounterpartyId",
                table: "Debts",
                column: "CounterpartyId",
                principalTable: "Counterparties",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_Transactions_Counterparties_CounterpartyId",
                table: "Transactions",
                column: "CounterpartyId",
                principalTable: "Counterparties",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            // Everyone already named on a debt becomes a payer or payee,
            // once per person (spacing and case ignored), and the debt and
            // the money that moved for it point to them.
            migrationBuilder.Sql("""
                INSERT INTO "Counterparties" ("UserId", "Name", "NormalizedName", "Kind", "IsActive", "CreatedAt", "UpdatedAt")
                SELECT DISTINCT ON (d."UserId", upper(regexp_replace(btrim(d."Counterparty"), '\s+', ' ', 'g')))
                    d."UserId",
                    regexp_replace(btrim(d."Counterparty"), '\s+', ' ', 'g'),
                    upper(regexp_replace(btrim(d."Counterparty"), '\s+', ' ', 'g')),
                    CASE WHEN d."Type" IN ('BankLoan', 'Mortgage', 'CreditCard', 'HirePurchase') THEN 'Organisation' ELSE 'Person' END,
                    TRUE,
                    now() AT TIME ZONE 'utc',
                    now() AT TIME ZONE 'utc'
                FROM "Debts" d
                WHERE btrim(d."Counterparty") <> ''
                ORDER BY d."UserId", upper(regexp_replace(btrim(d."Counterparty"), '\s+', ' ', 'g')), d."Id";
                """);

            migrationBuilder.Sql("""
                UPDATE "Debts" d
                SET "CounterpartyId" = c."Id"
                FROM "Counterparties" c
                WHERE c."UserId" = d."UserId"
                  AND c."NormalizedName" = upper(regexp_replace(btrim(d."Counterparty"), '\s+', ' ', 'g'));
                """);

            migrationBuilder.Sql("""
                UPDATE "Transactions" t
                SET "CounterpartyId" = d."CounterpartyId"
                FROM "Debts" d
                WHERE t."DebtId" = d."Id" AND d."CounterpartyId" IS NOT NULL;
                """);

            migrationBuilder.Sql("""
                UPDATE "Transactions" t
                SET "CounterpartyId" = d."CounterpartyId"
                FROM "DebtPayments" p
                JOIN "Debts" d ON d."Id" = p."DebtId"
                WHERE t."DebtPaymentId" = p."Id" AND d."CounterpartyId" IS NOT NULL;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Debts_Counterparties_CounterpartyId",
                table: "Debts");

            migrationBuilder.DropForeignKey(
                name: "FK_Transactions_Counterparties_CounterpartyId",
                table: "Transactions");

            migrationBuilder.DropTable(
                name: "Counterparties");

            migrationBuilder.DropIndex(
                name: "IX_Transactions_CounterpartyId",
                table: "Transactions");

            migrationBuilder.DropIndex(
                name: "IX_Transactions_UserId_CounterpartyId",
                table: "Transactions");

            migrationBuilder.DropIndex(
                name: "IX_Debts_CounterpartyId",
                table: "Debts");

            migrationBuilder.DropColumn(
                name: "CounterpartyId",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "CounterpartyId",
                table: "Debts");

            migrationBuilder.DropColumn(
                name: "Group",
                table: "Categories");
        }
    }
}
