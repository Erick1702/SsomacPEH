using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ssomac.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RelacionesFormularios : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_versiones_plantilla_plantillas_plantilla_formulario_id",
                table: "versiones_plantilla");

            migrationBuilder.DropIndex(
                name: "ix_versiones_plantilla_plantilla_formulario_id",
                table: "versiones_plantilla");

            migrationBuilder.DropColumn(
                name: "plantilla_formulario_id",
                table: "versiones_plantilla");

            migrationBuilder.CreateIndex(
                name: "ix_registros_version_plantilla_id",
                table: "registros",
                column: "version_plantilla_id");

            migrationBuilder.AddForeignKey(
                name: "fk_registro_activos_activos_activo_id",
                table: "registro_activos",
                column: "activo_id",
                principalTable: "activos",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_registros_versiones_plantilla_version_plantilla_id",
                table: "registros",
                column: "version_plantilla_id",
                principalTable: "versiones_plantilla",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_versiones_plantilla_plantillas_plantilla_id",
                table: "versiones_plantilla",
                column: "plantilla_id",
                principalTable: "plantillas",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_registro_activos_activos_activo_id",
                table: "registro_activos");

            migrationBuilder.DropForeignKey(
                name: "fk_registros_versiones_plantilla_version_plantilla_id",
                table: "registros");

            migrationBuilder.DropForeignKey(
                name: "fk_versiones_plantilla_plantillas_plantilla_id",
                table: "versiones_plantilla");

            migrationBuilder.DropIndex(
                name: "ix_registros_version_plantilla_id",
                table: "registros");

            migrationBuilder.AddColumn<Guid>(
                name: "plantilla_formulario_id",
                table: "versiones_plantilla",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_versiones_plantilla_plantilla_formulario_id",
                table: "versiones_plantilla",
                column: "plantilla_formulario_id");

            migrationBuilder.AddForeignKey(
                name: "fk_versiones_plantilla_plantillas_plantilla_formulario_id",
                table: "versiones_plantilla",
                column: "plantilla_formulario_id",
                principalTable: "plantillas",
                principalColumn: "id");
        }
    }
}
