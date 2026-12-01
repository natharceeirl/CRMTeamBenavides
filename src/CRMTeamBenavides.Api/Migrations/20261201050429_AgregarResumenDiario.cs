using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CRMTeamBenavides.Api.Migrations
{
    /// <inheritdoc />
    public partial class AgregarResumenDiario : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ResumenDiarioId",
                table: "OutboxComprobantes",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CorrelativosDiarios",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Tipo = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    Fecha = table.Column<DateOnly>(type: "date", nullable: false),
                    Ultimo = table.Column<int>(type: "integer", nullable: false),
                    FechaCreacion = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    FechaModificacion = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreadoPorId = table.Column<Guid>(type: "uuid", nullable: true),
                    ModificadoPorId = table.Column<Guid>(type: "uuid", nullable: true),
                    Activo = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CorrelativosDiarios", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ResumenesDiarios",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Identificador = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    FechaGeneracion = table.Column<DateOnly>(type: "date", nullable: false),
                    Correlativo = table.Column<int>(type: "integer", nullable: false),
                    FechaReferencia = table.Column<DateOnly>(type: "date", nullable: false),
                    Estado = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    CantidadLineas = table.Column<int>(type: "integer", nullable: false),
                    Ticket = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    SunatCodigoRespuesta = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    SunatDescripcionRespuesta = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    XmlRutaRelativa = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    XmlHashSha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    CdrRutaRelativa = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CdrHashSha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    FechaCreacion = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    FechaModificacion = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreadoPorId = table.Column<Guid>(type: "uuid", nullable: true),
                    ModificadoPorId = table.Column<Guid>(type: "uuid", nullable: true),
                    Activo = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ResumenesDiarios", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ResumenDiarioDetalles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ResumenDiarioId = table.Column<Guid>(type: "uuid", nullable: false),
                    ComprobanteId = table.Column<Guid>(type: "uuid", nullable: false),
                    Linea = table.Column<int>(type: "integer", nullable: false),
                    Condicion = table.Column<int>(type: "integer", nullable: false),
                    FechaCreacion = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    FechaModificacion = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreadoPorId = table.Column<Guid>(type: "uuid", nullable: true),
                    ModificadoPorId = table.Column<Guid>(type: "uuid", nullable: true),
                    Activo = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ResumenDiarioDetalles", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ResumenDiarioDetalles_Comprobantes_ComprobanteId",
                        column: x => x.ComprobanteId,
                        principalTable: "Comprobantes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ResumenDiarioDetalles_ResumenesDiarios_ResumenDiarioId",
                        column: x => x.ResumenDiarioId,
                        principalTable: "ResumenesDiarios",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OutboxComprobantes_ResumenDiarioId",
                table: "OutboxComprobantes",
                column: "ResumenDiarioId");

            migrationBuilder.CreateIndex(
                name: "IX_Comprobantes_Tipo_Serie_Numero",
                table: "Comprobantes",
                columns: new[] { "Tipo", "Serie", "Numero" },
                unique: true,
                filter: "\"Activo\" = true AND \"Serie\" IS NOT NULL AND \"Numero\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CorrelativosDiarios_Tipo_Fecha",
                table: "CorrelativosDiarios",
                columns: new[] { "Tipo", "Fecha" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ResumenDiarioDetalles_ComprobanteId",
                table: "ResumenDiarioDetalles",
                column: "ComprobanteId");

            migrationBuilder.CreateIndex(
                name: "IX_ResumenDiarioDetalles_ResumenDiarioId_Linea",
                table: "ResumenDiarioDetalles",
                columns: new[] { "ResumenDiarioId", "Linea" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ResumenesDiarios_Estado",
                table: "ResumenesDiarios",
                column: "Estado");

            migrationBuilder.CreateIndex(
                name: "IX_ResumenesDiarios_Identificador",
                table: "ResumenesDiarios",
                column: "Identificador",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_OutboxComprobantes_ResumenesDiarios_ResumenDiarioId",
                table: "OutboxComprobantes",
                column: "ResumenDiarioId",
                principalTable: "ResumenesDiarios",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_OutboxComprobantes_ResumenesDiarios_ResumenDiarioId",
                table: "OutboxComprobantes");

            migrationBuilder.DropTable(
                name: "CorrelativosDiarios");

            migrationBuilder.DropTable(
                name: "ResumenDiarioDetalles");

            migrationBuilder.DropTable(
                name: "ResumenesDiarios");

            migrationBuilder.DropIndex(
                name: "IX_OutboxComprobantes_ResumenDiarioId",
                table: "OutboxComprobantes");

            migrationBuilder.DropIndex(
                name: "IX_Comprobantes_Tipo_Serie_Numero",
                table: "Comprobantes");

            migrationBuilder.DropColumn(
                name: "ResumenDiarioId",
                table: "OutboxComprobantes");
        }
    }
}
