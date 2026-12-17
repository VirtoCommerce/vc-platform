using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VirtoCommerce.Platform.Data.PostgreSql.Migrations.Security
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
                    Id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    UserId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Name = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ModifiedDate = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedBy = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    ModifiedBy = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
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
                });

            migrationBuilder.CreateIndex(
                name: "IX_PlatformUserAuthenticationScheme_UserId_Name",
                table: "PlatformUserAuthenticationScheme",
                columns: new[] { "UserId", "Name" },
                unique: true);

            // Accounts that never had a password and already signed in (with SSO or an API key) are employee or
            // integration accounts: their Password method is disabled. Customers keep it: the storefront lets them set one.
            migrationBuilder.Sql(@"
INSERT INTO ""PlatformUserAuthenticationScheme"" (""Id"", ""UserId"", ""Name"", ""IsActive"", ""CreatedDate"", ""CreatedBy"")
SELECT md5(random()::text || clock_timestamp()::text || u.""Id""), u.""Id"", 'Password', FALSE, NOW(), 'migration'
FROM ""AspNetUsers"" u
WHERE u.""PasswordHash"" IS NULL AND u.""LastLoginDate"" IS NOT NULL AND u.""UserType"" <> 'Customer'
  AND NOT EXISTS (SELECT 1 FROM ""PlatformUserAuthenticationScheme"" s WHERE s.""UserId"" = u.""Id"" AND s.""Name"" = 'Password');
");

            // Setting another user's password needs platform:security:update:password and changing another user's email needs
            // platform:security:update:email. Roles that could do both with platform:security:update keep that right: they get
            // the new permissions with the same scope, and an administrator can take them away.
            migrationBuilder.Sql(@"
INSERT INTO ""AspNetRoleClaims"" (""RoleId"", ""ClaimType"", ""ClaimValue"")
SELECT c.""RoleId"", c.""ClaimType"", 'platform:security:update:password' || substr(c.""ClaimValue"", length('platform:security:update') + 1)
FROM ""AspNetRoleClaims"" c
WHERE c.""ClaimType"" = 'permission' AND (c.""ClaimValue"" = 'platform:security:update' OR c.""ClaimValue"" LIKE 'platform:security:update|%')
  AND NOT EXISTS (SELECT 1 FROM ""AspNetRoleClaims"" k WHERE k.""RoleId"" = c.""RoleId"" AND k.""ClaimType"" = 'permission'
    AND (k.""ClaimValue"" = 'platform:security:update:password' OR k.""ClaimValue"" LIKE 'platform:security:update:password|%'));
");
            migrationBuilder.Sql(@"
INSERT INTO ""AspNetRoleClaims"" (""RoleId"", ""ClaimType"", ""ClaimValue"")
SELECT c.""RoleId"", c.""ClaimType"", 'platform:security:update:email' || substr(c.""ClaimValue"", length('platform:security:update') + 1)
FROM ""AspNetRoleClaims"" c
WHERE c.""ClaimType"" = 'permission' AND (c.""ClaimValue"" = 'platform:security:update' OR c.""ClaimValue"" LIKE 'platform:security:update|%')
  AND NOT EXISTS (SELECT 1 FROM ""AspNetRoleClaims"" k WHERE k.""RoleId"" = c.""RoleId"" AND k.""ClaimType"" = 'permission'
    AND (k.""ClaimValue"" = 'platform:security:update:email' OR k.""ClaimValue"" LIKE 'platform:security:update:email|%'));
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
