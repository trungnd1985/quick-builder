using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace QuickBuilder.Media.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddImagePresetsAndDerivations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "file_derivations",
                schema: "media",
                columns: table => new
                {
                    file_id = table.Column<Guid>(type: "uuid", nullable: false),
                    site_id = table.Column<Guid>(type: "uuid", nullable: false),
                    attempt_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_file_id = table.Column<Guid>(type: "uuid", nullable: true),
                    source_content_version = table.Column<int>(type: "integer", nullable: false),
                    source_width = table.Column<int>(type: "integer", nullable: false),
                    source_height = table.Column<int>(type: "integer", nullable: false),
                    preset_key = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    preset_id = table.Column<Guid>(type: "uuid", nullable: true),
                    preset_name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    area_x = table.Column<int>(type: "integer", nullable: false),
                    area_y = table.Column<int>(type: "integer", nullable: false),
                    area_width = table.Column<int>(type: "integer", nullable: false),
                    area_height = table.Column<int>(type: "integer", nullable: false),
                    target_width = table.Column<int>(type: "integer", nullable: true),
                    target_height = table.Column<int>(type: "integer", nullable: true),
                    enlarged = table.Column<bool>(type: "boolean", nullable: false),
                    format = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_file_derivations", x => x.file_id);
                    table.CheckConstraint("ck_file_derivations_area", "area_x >= 0 AND area_y >= 0 AND area_width > 0 AND area_height > 0");
                    table.CheckConstraint("ck_file_derivations_format", "format IN ('original', 'jpeg', 'png', 'webp')");
                    table.CheckConstraint("ck_file_derivations_target", "(target_width IS NULL) = (target_height IS NULL)");
                    table.ForeignKey(
                        name: "fk_file_derivations_file",
                        column: x => x.file_id,
                        principalSchema: "media",
                        principalTable: "media_files",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "image_preset_lists",
                schema: "media",
                columns: table => new
                {
                    site_id = table.Column<Guid>(type: "uuid", nullable: false),
                    entries = table.Column<string>(type: "jsonb", nullable: false),
                    revision = table.Column<long>(type: "bigint", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_by = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_image_preset_lists", x => x.site_id);
                    table.CheckConstraint("ck_image_preset_lists_revision", "revision >= 1");
                });

            migrationBuilder.CreateIndex(
                name: "ix_file_derivations_site_attempt",
                schema: "media",
                table: "file_derivations",
                columns: new[] { "site_id", "attempt_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "file_derivations",
                schema: "media");

            migrationBuilder.DropTable(
                name: "image_preset_lists",
                schema: "media");
        }
    }
}
