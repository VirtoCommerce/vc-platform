using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VirtoCommerce.Platform.Data.MySql.Migrations.Security
{
    /// <inheritdoc />
    public partial class AddUserAuthenticationScheme : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PlatformUserAuthenticationScheme",
                columns: table => new
                {
                    Id = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    UserId = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    Name = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    IsActive = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    CreatedDate = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    ModifiedDate = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    CreatedBy = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4"),
                    ModifiedBy = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true)
                        .Annotation("MySql:CharSet", "utf8mb4")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlatformUserAuthenticationScheme", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PlatformUserAuthenticationScheme_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySql:CharSet", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_PlatformUserAuthenticationScheme_UserId_Name",
                table: "PlatformUserAuthenticationScheme",
                columns: new[] { "UserId", "Name" },
                unique: true);

            // Accounts that never had a password and already signed in (with SSO or an API key) are employee or
            // integration accounts: their Password method is disabled. Customers keep it: the storefront lets them set one.
            migrationBuilder.Sql(@"
INSERT INTO `PlatformUserAuthenticationScheme` (`Id`, `UserId`, `Name`, `IsActive`, `CreatedDate`, `CreatedBy`)
SELECT UUID(), u.`Id`, 'Password', 0, UTC_TIMESTAMP(6), 'migration'
FROM `AspNetUsers` u
WHERE u.`PasswordHash` IS NULL AND u.`LastLoginDate` IS NOT NULL AND u.`UserType` <> 'Customer'
  AND NOT EXISTS (SELECT 1 FROM `PlatformUserAuthenticationScheme` s WHERE s.`UserId` = u.`Id` AND s.`Name` = 'Password');
");

            // Setting another user's password needs platform:security:update:password and changing another user's email needs
            // platform:security:update:email. Roles that could do both with platform:security:update keep that right: they get
            // the new permissions with the same scope, and an administrator can take them away.
            migrationBuilder.Sql(@"
INSERT INTO `AspNetRoleClaims` (`RoleId`, `ClaimType`, `ClaimValue`)
SELECT c.`RoleId`, c.`ClaimType`, CONCAT('platform:security:update:password', SUBSTRING(c.`ClaimValue`, CHAR_LENGTH('platform:security:update') + 1))
FROM `AspNetRoleClaims` c
WHERE c.`ClaimType` = 'permission' AND (c.`ClaimValue` = 'platform:security:update' OR c.`ClaimValue` LIKE 'platform:security:update|%')
  AND NOT EXISTS (SELECT 1 FROM (SELECT * FROM `AspNetRoleClaims`) k WHERE k.`RoleId` = c.`RoleId` AND k.`ClaimType` = 'permission'
    AND (k.`ClaimValue` = 'platform:security:update:password' OR k.`ClaimValue` LIKE 'platform:security:update:password|%'));
");
            migrationBuilder.Sql(@"
INSERT INTO `AspNetRoleClaims` (`RoleId`, `ClaimType`, `ClaimValue`)
SELECT c.`RoleId`, c.`ClaimType`, CONCAT('platform:security:update:email', SUBSTRING(c.`ClaimValue`, CHAR_LENGTH('platform:security:update') + 1))
FROM `AspNetRoleClaims` c
WHERE c.`ClaimType` = 'permission' AND (c.`ClaimValue` = 'platform:security:update' OR c.`ClaimValue` LIKE 'platform:security:update|%')
  AND NOT EXISTS (SELECT 1 FROM (SELECT * FROM `AspNetRoleClaims`) k WHERE k.`RoleId` = c.`RoleId` AND k.`ClaimType` = 'permission'
    AND (k.`ClaimValue` = 'platform:security:update:email' OR k.`ClaimValue` LIKE 'platform:security:update:email|%'));
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PlatformUserAuthenticationScheme");
        }
    }
}
