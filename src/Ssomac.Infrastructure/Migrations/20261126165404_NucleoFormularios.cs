using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ssomac.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class NucleoFormularios : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "activos",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    tipo = table.Column<int>(type: "integer", nullable: false),
                    codigo = table.Column<string>(type: "text", nullable: false),
                    nombre = table.Column<string>(type: "text", nullable: false),
                    ubicacion = table.Column<string>(type: "text", nullable: true),
                    fecha_vencimiento = table.Column<DateOnly>(type: "date", nullable: true),
                    datos_json = table.Column<string>(type: "jsonb", nullable: false),
                    esta_activo = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_activos", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "plantillas",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    codigo = table.Column<string>(type: "text", nullable: false),
                    nombre = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_plantillas", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "registros",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    version_plantilla_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tecnico_id = table.Column<Guid>(type: "uuid", nullable: false),
                    estado = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    lugar = table.Column<string>(type: "text", nullable: true),
                    fecha_inspeccion = table.Column<DateOnly>(type: "date", nullable: false),
                    respuestas_json = table.Column<string>(type: "jsonb", nullable: false),
                    fecha_dispositivo_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    fecha_servidor_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    latitud = table.Column<double>(type: "double precision", nullable: true),
                    longitud = table.Column<double>(type: "double precision", nullable: true),
                    revision = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_registros", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "versiones_plantilla",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    plantilla_id = table.Column<Guid>(type: "uuid", nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false),
                    definicion_json = table.Column<string>(type: "jsonb", nullable: false),
                    fecha_revision = table.Column<DateOnly>(type: "date", nullable: false),
                    vigente = table.Column<bool>(type: "boolean", nullable: false),
                    creado_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    plantilla_formulario_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_versiones_plantilla", x => x.id);
                    table.ForeignKey(
                        name: "fk_versiones_plantilla_plantillas_plantilla_formulario_id",
                        column: x => x.plantilla_formulario_id,
                        principalTable: "plantillas",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "acciones",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    registro_id = table.Column<Guid>(type: "uuid", nullable: false),
                    activo_id = table.Column<Guid>(type: "uuid", nullable: true),
                    clasificacion = table.Column<char>(type: "character(1)", nullable: false),
                    descripcion = table.Column<string>(type: "text", nullable: false),
                    responsable_id = table.Column<Guid>(type: "uuid", nullable: true),
                    responsable_texto = table.Column<string>(type: "text", nullable: true),
                    fecha_limite_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    fecha_cierre_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    estado = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_acciones", x => x.id);
                    table.ForeignKey(
                        name: "fk_acciones_registros_registro_id",
                        column: x => x.registro_id,
                        principalTable: "registros",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "adjuntos",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    registro_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tipo = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    campo_ref = table.Column<string>(type: "text", nullable: false),
                    ruta = table.Column<string>(type: "text", nullable: false),
                    content_type = table.Column<string>(type: "text", nullable: false),
                    tamano = table.Column<long>(type: "bigint", nullable: false),
                    hash_sha256 = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_adjuntos", x => x.id);
                    table.ForeignKey(
                        name: "fk_adjuntos_registros_registro_id",
                        column: x => x.registro_id,
                        principalTable: "registros",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "registro_activos",
                columns: table => new
                {
                    registro_id = table.Column<Guid>(type: "uuid", nullable: false),
                    activo_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tiene_anomalias = table.Column<bool>(type: "boolean", nullable: false),
                    clasificacion = table.Column<char>(type: "character(1)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_registro_activos", x => new { x.registro_id, x.activo_id });
                    table.ForeignKey(
                        name: "fk_registro_activos_registros_registro_id",
                        column: x => x.registro_id,
                        principalTable: "registros",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "revisiones",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    registro_id = table.Column<Guid>(type: "uuid", nullable: false),
                    revisor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    decision = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    comentario = table.Column<string>(type: "text", nullable: true),
                    numero_revision = table.Column<int>(type: "integer", nullable: false),
                    fecha_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_revisiones", x => x.id);
                    table.ForeignKey(
                        name: "fk_revisiones_registros_registro_id",
                        column: x => x.registro_id,
                        principalTable: "registros",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_acciones_estado_fecha_limite_utc",
                table: "acciones",
                columns: new[] { "estado", "fecha_limite_utc" });

            migrationBuilder.CreateIndex(
                name: "ix_acciones_registro_id",
                table: "acciones",
                column: "registro_id");

            migrationBuilder.CreateIndex(
                name: "ix_activos_fecha_vencimiento",
                table: "activos",
                column: "fecha_vencimiento");

            migrationBuilder.CreateIndex(
                name: "ix_activos_tipo_codigo",
                table: "activos",
                columns: new[] { "tipo", "codigo" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_adjuntos_registro_id",
                table: "adjuntos",
                column: "registro_id");

            migrationBuilder.CreateIndex(
                name: "ix_plantillas_codigo",
                table: "plantillas",
                column: "codigo",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_registro_activos_activo_id",
                table: "registro_activos",
                column: "activo_id");

            migrationBuilder.CreateIndex(
                name: "ix_registros_estado_fecha_inspeccion",
                table: "registros",
                columns: new[] { "estado", "fecha_inspeccion" });

            migrationBuilder.CreateIndex(
                name: "ix_registros_tecnico_id",
                table: "registros",
                column: "tecnico_id");

            migrationBuilder.CreateIndex(
                name: "ix_revisiones_registro_id",
                table: "revisiones",
                column: "registro_id");

            migrationBuilder.CreateIndex(
                name: "ix_versiones_plantilla_plantilla_formulario_id",
                table: "versiones_plantilla",
                column: "plantilla_formulario_id");

            migrationBuilder.CreateIndex(
                name: "ix_versiones_plantilla_plantilla_id_version",
                table: "versiones_plantilla",
                columns: new[] { "plantilla_id", "version" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "acciones");

            migrationBuilder.DropTable(
                name: "activos");

            migrationBuilder.DropTable(
                name: "adjuntos");

            migrationBuilder.DropTable(
                name: "registro_activos");

            migrationBuilder.DropTable(
                name: "revisiones");

            migrationBuilder.DropTable(
                name: "versiones_plantilla");

            migrationBuilder.DropTable(
                name: "registros");

            migrationBuilder.DropTable(
                name: "plantillas");
        }
    }
}
