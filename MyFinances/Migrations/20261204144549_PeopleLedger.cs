using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MyFinances.Migrations
{
    /// <inheritdoc />
    public partial class PeopleLedger : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "FromExpenseCategoryId",
                table: "Debts",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "GiftAskAfter",
                table: "Counterparties",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "RemindOn",
                table: "Counterparties",
                type: "date",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FromExpenseCategoryId",
                table: "Debts");

            migrationBuilder.DropColumn(
                name: "GiftAskAfter",
                table: "Counterparties");

            migrationBuilder.DropColumn(
                name: "RemindOn",
                table: "Counterparties");
        }
    }
}
