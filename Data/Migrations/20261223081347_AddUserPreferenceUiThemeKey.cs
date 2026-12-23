using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DocMgr.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddUserPreferenceUiThemeKey : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "UiThemeKey",
                table: "UserPreferences",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "SurveyTeal");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "UiThemeKey",
                table: "UserPreferences");
        }
    }
}
