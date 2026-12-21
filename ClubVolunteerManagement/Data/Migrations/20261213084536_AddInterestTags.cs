using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClubVolunteerManagement.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddInterestTags : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Tags",
                table: "Clubs",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "InterestTags",
                table: "AspNetUsers",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Tags",
                table: "Clubs");

            migrationBuilder.DropColumn(
                name: "InterestTags",
                table: "AspNetUsers");
        }
    }
}
