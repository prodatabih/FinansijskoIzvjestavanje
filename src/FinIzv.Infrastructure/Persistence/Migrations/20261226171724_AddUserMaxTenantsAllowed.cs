using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinIzv.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddUserMaxTenantsAllowed : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "MaxTenantsAllowed",
                table: "AspNetUsers",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "MaxTenantsAllowed",
                table: "AspNetUsers");
        }
    }
}
