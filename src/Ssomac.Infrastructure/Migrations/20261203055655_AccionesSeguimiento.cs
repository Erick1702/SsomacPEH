using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ssomac.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AccionesSeguimiento : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "responsable_texto",
                table: "acciones",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "cerrada_por_id",
                table: "acciones",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "inicio_utc",
                table: "acciones",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<string>(
                name: "nota_cierre",
                table: "acciones",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "cerrada_por_id",
                table: "acciones");

            migrationBuilder.DropColumn(
                name: "inicio_utc",
                table: "acciones");

            migrationBuilder.DropColumn(
                name: "nota_cierre",
                table: "acciones");

            migrationBuilder.AlterColumn<string>(
                name: "responsable_texto",
                table: "acciones",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(200)",
                oldMaxLength: 200,
                oldNullable: true);
        }
    }
}
