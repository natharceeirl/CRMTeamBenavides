using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CRMTeamBenavides.Api.Migrations
{
    /// <inheritdoc />
    public partial class AgregarDetraccionYCuotas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "MedioPagoDetraccionCodigo",
                table: "EmisoresElectronicos",
                type: "character varying(3)",
                maxLength: 3,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CodigoTipoOperacion",
                table: "Comprobantes",
                type: "character varying(4)",
                maxLength: 4,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DetraccionCodigoBienServicio",
                table: "Comprobantes",
                type: "character varying(3)",
                maxLength: 3,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DetraccionCuentaBanco",
                table: "Comprobantes",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DetraccionMedioPagoCodigo",
                table: "Comprobantes",
                type: "character varying(3)",
                maxLength: 3,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "DetraccionMonto",
                table: "Comprobantes",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "DetraccionPorcentaje",
                table: "Comprobantes",
                type: "numeric(5,2)",
                precision: 5,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "MontoNetoPendiente",
                table: "Comprobantes",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "TieneDetraccion",
                table: "Comprobantes",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "CuotasComprobante",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ComprobanteId = table.Column<Guid>(type: "uuid", nullable: false),
                    Numero = table.Column<int>(type: "integer", nullable: false),
                    Monto = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    FechaVencimiento = table.Column<DateOnly>(type: "date", nullable: false),
                    FechaCreacion = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    FechaModificacion = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreadoPorId = table.Column<Guid>(type: "uuid", nullable: true),
                    ModificadoPorId = table.Column<Guid>(type: "uuid", nullable: true),
                    Activo = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CuotasComprobante", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CuotasComprobante_Comprobantes_ComprobanteId",
                        column: x => x.ComprobanteId,
                        principalTable: "Comprobantes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CuotasComprobante_ComprobanteId",
                table: "CuotasComprobante",
                column: "ComprobanteId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CuotasComprobante");

            migrationBuilder.DropColumn(
                name: "MedioPagoDetraccionCodigo",
                table: "EmisoresElectronicos");

            migrationBuilder.DropColumn(
                name: "CodigoTipoOperacion",
                table: "Comprobantes");

            migrationBuilder.DropColumn(
                name: "DetraccionCodigoBienServicio",
                table: "Comprobantes");

            migrationBuilder.DropColumn(
                name: "DetraccionCuentaBanco",
                table: "Comprobantes");

            migrationBuilder.DropColumn(
                name: "DetraccionMedioPagoCodigo",
                table: "Comprobantes");

            migrationBuilder.DropColumn(
                name: "DetraccionMonto",
                table: "Comprobantes");

            migrationBuilder.DropColumn(
                name: "DetraccionPorcentaje",
                table: "Comprobantes");

            migrationBuilder.DropColumn(
                name: "MontoNetoPendiente",
                table: "Comprobantes");

            migrationBuilder.DropColumn(
                name: "TieneDetraccion",
                table: "Comprobantes");
        }
    }
}
