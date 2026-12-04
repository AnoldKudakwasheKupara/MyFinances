using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MyFinances.Migrations
{
    /// <inheritdoc />
    public partial class MonthlyPlan : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Plans",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UserId = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    EffectiveFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    PayDay = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plans", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Plans_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PlanIncomes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UserId = table.Column<int>(type: "integer", nullable: false),
                    PlanId = table.Column<int>(type: "integer", nullable: false),
                    CounterpartyId = table.Column<int>(type: "integer", nullable: false),
                    ExpectedAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    Frequency = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    IsGuaranteed = table.Column<bool>(type: "boolean", nullable: false),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlanIncomes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PlanIncomes_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PlanIncomes_Counterparties_CounterpartyId",
                        column: x => x.CounterpartyId,
                        principalTable: "Counterparties",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PlanIncomes_Plans_PlanId",
                        column: x => x.PlanId,
                        principalTable: "Plans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PlanLines",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UserId = table.Column<int>(type: "integer", nullable: false),
                    PlanId = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    CategoryId = table.Column<int>(type: "integer", nullable: true),
                    Group = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    MemberId = table.Column<int>(type: "integer", nullable: true),
                    Mode = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Value = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    PlanIncomeId = table.Column<int>(type: "integer", nullable: true),
                    Behaviour = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    Rollover = table.Column<bool>(type: "boolean", nullable: false),
                    Ceiling = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    SortOrder = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlanLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PlanLines_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PlanLines_Categories_CategoryId",
                        column: x => x.CategoryId,
                        principalTable: "Categories",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PlanLines_HouseholdMembers_MemberId",
                        column: x => x.MemberId,
                        principalTable: "HouseholdMembers",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PlanLines_PlanIncomes_PlanIncomeId",
                        column: x => x.PlanIncomeId,
                        principalTable: "PlanIncomes",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_PlanLines_Plans_PlanId",
                        column: x => x.PlanId,
                        principalTable: "Plans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PlanAdjustments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UserId = table.Column<int>(type: "integer", nullable: false),
                    PlanId = table.Column<int>(type: "integer", nullable: false),
                    CycleStart = table.Column<DateOnly>(type: "date", nullable: false),
                    FromLineId = table.Column<int>(type: "integer", nullable: true),
                    ToLineId = table.Column<int>(type: "integer", nullable: true),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlanAdjustments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PlanAdjustments_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PlanAdjustments_PlanLines_FromLineId",
                        column: x => x.FromLineId,
                        principalTable: "PlanLines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_PlanAdjustments_PlanLines_ToLineId",
                        column: x => x.ToLineId,
                        principalTable: "PlanLines",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_PlanAdjustments_Plans_PlanId",
                        column: x => x.PlanId,
                        principalTable: "Plans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PlanAdjustments_FromLineId",
                table: "PlanAdjustments",
                column: "FromLineId");

            migrationBuilder.CreateIndex(
                name: "IX_PlanAdjustments_PlanId",
                table: "PlanAdjustments",
                column: "PlanId");

            migrationBuilder.CreateIndex(
                name: "IX_PlanAdjustments_ToLineId",
                table: "PlanAdjustments",
                column: "ToLineId");

            migrationBuilder.CreateIndex(
                name: "IX_PlanAdjustments_UserId_CycleStart",
                table: "PlanAdjustments",
                columns: new[] { "UserId", "CycleStart" });

            migrationBuilder.CreateIndex(
                name: "IX_PlanIncomes_CounterpartyId",
                table: "PlanIncomes",
                column: "CounterpartyId");

            migrationBuilder.CreateIndex(
                name: "IX_PlanIncomes_PlanId",
                table: "PlanIncomes",
                column: "PlanId");

            migrationBuilder.CreateIndex(
                name: "IX_PlanIncomes_UserId",
                table: "PlanIncomes",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_PlanLines_CategoryId",
                table: "PlanLines",
                column: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_PlanLines_MemberId",
                table: "PlanLines",
                column: "MemberId");

            migrationBuilder.CreateIndex(
                name: "IX_PlanLines_PlanId",
                table: "PlanLines",
                column: "PlanId");

            migrationBuilder.CreateIndex(
                name: "IX_PlanLines_PlanIncomeId",
                table: "PlanLines",
                column: "PlanIncomeId");

            migrationBuilder.CreateIndex(
                name: "IX_PlanLines_UserId",
                table: "PlanLines",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_Plans_UserId_EffectiveFrom",
                table: "Plans",
                columns: new[] { "UserId", "EffectiveFrom" },
                unique: true);

            // Everyone with budgets running today starts with a plan made
            // from them. The budgets stay, for older versions of the app.
            migrationBuilder.Sql(PlanFromBudgets.Sql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PlanAdjustments");

            migrationBuilder.DropTable(
                name: "PlanLines");

            migrationBuilder.DropTable(
                name: "PlanIncomes");

            migrationBuilder.DropTable(
                name: "Plans");
        }
    }
}
