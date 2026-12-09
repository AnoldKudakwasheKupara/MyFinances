using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MyFinances.Migrations
{
    /// <inheritdoc />
    public partial class NameTheHiddenAccount : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The hidden account entries with no account go to was called "Cash",
            // which showed up wherever an entry's account is named and looked like
            // a real cash account. Only its name changes.
            migrationBuilder.Sql("UPDATE \"Accounts\" SET \"Name\" = 'No account' WHERE \"IsAutomatic\";");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("UPDATE \"Accounts\" SET \"Name\" = 'Cash' WHERE \"IsAutomatic\";");
        }
    }
}
