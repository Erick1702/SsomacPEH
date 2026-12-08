using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ssomac.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ActivosActualizadoUtc : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "actualizado_utc",
                table: "activos",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.CreateIndex(
                name: "ix_activos_actualizado_utc",
                table: "activos",
                column: "actualizado_utc");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_activos_actualizado_utc",
                table: "activos");

            migrationBuilder.DropColumn(
                name: "actualizado_utc",
                table: "activos");
        }
    }
}
