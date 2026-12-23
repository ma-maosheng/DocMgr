using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DocMgr.Data.Migrations
{
    /// <inheritdoc />
    public partial class ChangeUserPreferenceUiThemeDefaultToFogGray : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "UiThemeKey",
                table: "UserPreferences",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "FogGray",
                oldClrType: typeof(string),
                oldType: "nvarchar(32)",
                oldMaxLength: 32,
                oldDefaultValue: "SurveyTeal");

            // 加列时写入的旧默认是测绘青绿。尚未另选色系的账号随新默认改为雾灰。
            migrationBuilder.Sql(
                "UPDATE [UserPreferences] SET [UiThemeKey] = N'FogGray' WHERE [UiThemeKey] = N'SurveyTeal';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "UiThemeKey",
                table: "UserPreferences",
                type: "nvarchar(32)",
                maxLength: 32,
                nullable: false,
                defaultValue: "SurveyTeal",
                oldClrType: typeof(string),
                oldType: "nvarchar(32)",
                oldMaxLength: 32,
                oldDefaultValue: "FogGray");
        }
    }
}
