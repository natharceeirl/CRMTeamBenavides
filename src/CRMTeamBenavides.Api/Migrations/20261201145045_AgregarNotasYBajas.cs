using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CRMTeamBenavides.Api.Migrations
{
    /// <inheritdoc />
    public partial class AgregarNotasYBajas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Comprobantes_VentaId",
                table: "Comprobantes");

            migrationBuilder.AddColumn<string>(
                name: "Tipo",
                table: "ResumenesDiarios",
                type: "character varying(2)",
                maxLength: 2,
                nullable: false,
                // Los resúmenes ya existentes son de boletas (RC); una baja (RA) solo la crea el Paso 5.
                defaultValue: "RC");

            migrationBuilder.AddColumn<string>(
                name: "MotivoBaja",
                table: "ResumenDiarioDetalles",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AlterColumn<Guid>(
                name: "VentaId",
                table: "Comprobantes",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.CreateTable(
                name: "DetallesNota",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ComprobanteId = table.Column<Guid>(type: "uuid", nullable: false),
                    Orden = table.Column<int>(type: "integer", nullable: false),
                    Descripcion = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    CodigoInterno = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    CodigoProductoSunat = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    CodigoUnidad = table.Column<string>(type: "character varying(5)", maxLength: 5, nullable: false),
                    Cantidad = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    TipoAfectacionIgv = table.Column<int>(type: "integer", nullable: false),
                    ValorVenta = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    Igv = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    PorcentajeIgv = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    FechaCreacion = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    FechaModificacion = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreadoPorId = table.Column<Guid>(type: "uuid", nullable: true),
                    ModificadoPorId = table.Column<Guid>(type: "uuid", nullable: true),
                    Activo = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DetallesNota", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DetallesNota_Comprobantes_ComprobanteId",
                        column: x => x.ComprobanteId,
                        principalTable: "Comprobantes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Comprobantes_VentaId",
                table: "Comprobantes",
                column: "VentaId",
                unique: true,
                filter: "\"VentaId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_DetallesNota_ComprobanteId",
                table: "DetallesNota",
                column: "ComprobanteId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DetallesNota");

            migrationBuilder.DropIndex(
                name: "IX_Comprobantes_VentaId",
                table: "Comprobantes");

            migrationBuilder.DropColumn(
                name: "Tipo",
                table: "ResumenesDiarios");

            migrationBuilder.DropColumn(
                name: "MotivoBaja",
                table: "ResumenDiarioDetalles");

            migrationBuilder.AlterColumn<Guid>(
                name: "VentaId",
                table: "Comprobantes",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Comprobantes_VentaId",
                table: "Comprobantes",
                column: "VentaId",
                unique: true);
        }
    }
}
