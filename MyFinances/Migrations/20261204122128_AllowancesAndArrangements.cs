using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MyFinances.Migrations
{
    /// <inheritdoc />
    public partial class AllowancesAndArrangements : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "OutsideArrangement",
                table: "Transactions",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CounterpartyId",
                table: "PlanLines",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ParentId",
                table: "PlanLines",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Arrangements",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UserId = table.Column<int>(type: "integer", nullable: false),
                    CounterpartyId = table.Column<int>(type: "integer", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    Frequency = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Note = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Arrangements", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Arrangements_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Arrangements_Counterparties_CounterpartyId",
                        column: x => x.CounterpartyId,
                        principalTable: "Counterparties",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PlanLines_CounterpartyId",
                table: "PlanLines",
                column: "CounterpartyId");

            migrationBuilder.CreateIndex(
                name: "IX_PlanLines_ParentId",
                table: "PlanLines",
                column: "ParentId");

            migrationBuilder.CreateIndex(
                name: "IX_Arrangements_CounterpartyId",
                table: "Arrangements",
                column: "CounterpartyId");

            migrationBuilder.CreateIndex(
                name: "IX_Arrangements_UserId_CounterpartyId",
                table: "Arrangements",
                columns: new[] { "UserId", "CounterpartyId" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_PlanLines_Counterparties_CounterpartyId",
                table: "PlanLines",
                column: "CounterpartyId",
                principalTable: "Counterparties",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_PlanLines_PlanLines_ParentId",
                table: "PlanLines",
                column: "ParentId",
                principalTable: "PlanLines",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_PlanLines_Counterparties_CounterpartyId",
                table: "PlanLines");

            migrationBuilder.DropForeignKey(
                name: "FK_PlanLines_PlanLines_ParentId",
                table: "PlanLines");

            migrationBuilder.DropTable(
                name: "Arrangements");

            migrationBuilder.DropIndex(
                name: "IX_PlanLines_CounterpartyId",
                table: "PlanLines");

            migrationBuilder.DropIndex(
                name: "IX_PlanLines_ParentId",
                table: "PlanLines");

            migrationBuilder.DropColumn(
                name: "OutsideArrangement",
                table: "Transactions");

            migrationBuilder.DropColumn(
                name: "CounterpartyId",
                table: "PlanLines");

            migrationBuilder.DropColumn(
                name: "ParentId",
                table: "PlanLines");
        }
    }
}
