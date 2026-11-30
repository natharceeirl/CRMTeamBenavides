using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CRMTeamBenavides.Api.Migrations
{
    /// <inheritdoc />
    public partial class AgregarFacturacionElectronica : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CodigoProductoSunat",
                table: "Productos",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CodigoUnidadSunat",
                table: "Productos",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CdrHashSha256",
                table: "Comprobantes",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CdrRutaRelativa",
                table: "Comprobantes",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CodigoMotivoNota",
                table: "Comprobantes",
                type: "character varying(2)",
                maxLength: 2,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ComprobanteAfectadoId",
                table: "Comprobantes",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CondicionPago",
                table: "Comprobantes",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Contado");

            migrationBuilder.AddColumn<string>(
                name: "EstadoSunat",
                table: "Comprobantes",
                type: "character varying(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "NoEnviado");

            migrationBuilder.AddColumn<string>(
                name: "HashFirma",
                table: "Comprobantes",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Moneda",
                table: "Comprobantes",
                type: "character varying(3)",
                maxLength: 3,
                nullable: false,
                defaultValue: "PEN");

            migrationBuilder.AddColumn<string>(
                name: "MotivoNota",
                table: "Comprobantes",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReceptorDireccion",
                table: "Comprobantes",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReceptorNumeroDocumento",
                table: "Comprobantes",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReceptorRazonSocial",
                table: "Comprobantes",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ReceptorTipoDocumento",
                table: "Comprobantes",
                type: "character varying(1)",
                maxLength: 1,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SunatCodigoRespuesta",
                table: "Comprobantes",
                type: "character varying(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SunatDescripcionRespuesta",
                table: "Comprobantes",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SunatTicket",
                table: "Comprobantes",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "TipoCambio",
                table: "Comprobantes",
                type: "numeric(10,4)",
                precision: 10,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "XmlHashSha256",
                table: "Comprobantes",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "XmlRutaRelativa",
                table: "Comprobantes",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CodigoTipoDocumentoSunat",
                table: "Clientes",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "EmisoresElectronicos",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Ruc = table.Column<string>(type: "character varying(11)", maxLength: 11, nullable: false),
                    RazonSocial = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    NombreComercial = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    DireccionFiscal = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Ubigeo = table.Column<string>(type: "character varying(6)", maxLength: 6, nullable: false),
                    CodigoEstablecimiento = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: false),
                    PreciosIncluyenIgv = table.Column<bool>(type: "boolean", nullable: false),
                    CuentaDetracciones = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    UsuarioSolPrincipal = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    Ambiente = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    CertificadoRutaRelativa = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CertificadoTitular = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    CertificadoVigenciaDesde = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CertificadoVigenciaHasta = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CertificadoThumbprint = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    FechaCreacion = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    FechaModificacion = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreadoPorId = table.Column<Guid>(type: "uuid", nullable: true),
                    ModificadoPorId = table.Column<Guid>(type: "uuid", nullable: true),
                    Activo = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmisoresElectronicos", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "OutboxComprobantes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ComprobanteId = table.Column<Guid>(type: "uuid", nullable: true),
                    Operacion = table.Column<int>(type: "integer", nullable: false),
                    IdempotencyKey = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    ReferenciaLote = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Estado = table.Column<int>(type: "integer", nullable: false),
                    Intentos = table.Column<int>(type: "integer", nullable: false),
                    MaxIntentos = table.Column<int>(type: "integer", nullable: false),
                    ProximoIntentoUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ReservadoHastaUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    FechaProcesadoUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Ticket = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    UltimoError = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    UltimoCodigoHttp = table.Column<int>(type: "integer", nullable: true),
                    HistorialIntentosJson = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: true),
                    FechaCreacion = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    FechaModificacion = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreadoPorId = table.Column<Guid>(type: "uuid", nullable: true),
                    ModificadoPorId = table.Column<Guid>(type: "uuid", nullable: true),
                    Activo = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OutboxComprobantes", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OutboxComprobantes_Comprobantes_ComprobanteId",
                        column: x => x.ComprobanteId,
                        principalTable: "Comprobantes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "SeriesComprobante",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TipoComprobante = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Serie = table.Column<string>(type: "character varying(4)", maxLength: 4, nullable: false),
                    NumeroInicial = table.Column<int>(type: "integer", nullable: false),
                    UltimoNumero = table.Column<int>(type: "integer", nullable: false),
                    Descripcion = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    FechaCreacion = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    FechaModificacion = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreadoPorId = table.Column<Guid>(type: "uuid", nullable: true),
                    ModificadoPorId = table.Column<Guid>(type: "uuid", nullable: true),
                    Activo = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SeriesComprobante", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Comprobantes_ComprobanteAfectadoId",
                table: "Comprobantes",
                column: "ComprobanteAfectadoId");

            migrationBuilder.CreateIndex(
                name: "IX_Comprobantes_EstadoSunat",
                table: "Comprobantes",
                column: "EstadoSunat");

            migrationBuilder.CreateIndex(
                name: "IX_EmisoresElectronicos_Ruc",
                table: "EmisoresElectronicos",
                column: "Ruc",
                unique: true,
                filter: "\"Activo\" = true");

            migrationBuilder.CreateIndex(
                name: "IX_OutboxComprobantes_ComprobanteId",
                table: "OutboxComprobantes",
                column: "ComprobanteId");

            migrationBuilder.CreateIndex(
                name: "IX_OutboxComprobantes_Estado_ProximoIntentoUtc_ReservadoHastaU~",
                table: "OutboxComprobantes",
                columns: new[] { "Estado", "ProximoIntentoUtc", "ReservadoHastaUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_OutboxComprobantes_IdempotencyKey",
                table: "OutboxComprobantes",
                column: "IdempotencyKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SeriesComprobante_TipoComprobante_Serie",
                table: "SeriesComprobante",
                columns: new[] { "TipoComprobante", "Serie" },
                unique: true,
                filter: "\"Activo\" = true");

            migrationBuilder.AddForeignKey(
                name: "FK_Comprobantes_Comprobantes_ComprobanteAfectadoId",
                table: "Comprobantes",
                column: "ComprobanteAfectadoId",
                principalTable: "Comprobantes",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Comprobantes_Comprobantes_ComprobanteAfectadoId",
                table: "Comprobantes");

            migrationBuilder.DropTable(
                name: "EmisoresElectronicos");

            migrationBuilder.DropTable(
                name: "OutboxComprobantes");

            migrationBuilder.DropTable(
                name: "SeriesComprobante");

            migrationBuilder.DropIndex(
                name: "IX_Comprobantes_ComprobanteAfectadoId",
                table: "Comprobantes");

            migrationBuilder.DropIndex(
                name: "IX_Comprobantes_EstadoSunat",
                table: "Comprobantes");

            migrationBuilder.DropColumn(
                name: "CodigoProductoSunat",
                table: "Productos");

            migrationBuilder.DropColumn(
                name: "CodigoUnidadSunat",
                table: "Productos");

            migrationBuilder.DropColumn(
                name: "CdrHashSha256",
                table: "Comprobantes");

            migrationBuilder.DropColumn(
                name: "CdrRutaRelativa",
                table: "Comprobantes");

            migrationBuilder.DropColumn(
                name: "CodigoMotivoNota",
                table: "Comprobantes");

            migrationBuilder.DropColumn(
                name: "ComprobanteAfectadoId",
                table: "Comprobantes");

            migrationBuilder.DropColumn(
                name: "CondicionPago",
                table: "Comprobantes");

            migrationBuilder.DropColumn(
                name: "EstadoSunat",
                table: "Comprobantes");

            migrationBuilder.DropColumn(
                name: "HashFirma",
                table: "Comprobantes");

            migrationBuilder.DropColumn(
                name: "Moneda",
                table: "Comprobantes");

            migrationBuilder.DropColumn(
                name: "MotivoNota",
                table: "Comprobantes");

            migrationBuilder.DropColumn(
                name: "ReceptorDireccion",
                table: "Comprobantes");

            migrationBuilder.DropColumn(
                name: "ReceptorNumeroDocumento",
                table: "Comprobantes");

            migrationBuilder.DropColumn(
                name: "ReceptorRazonSocial",
                table: "Comprobantes");

            migrationBuilder.DropColumn(
                name: "ReceptorTipoDocumento",
                table: "Comprobantes");

            migrationBuilder.DropColumn(
                name: "SunatCodigoRespuesta",
                table: "Comprobantes");

            migrationBuilder.DropColumn(
                name: "SunatDescripcionRespuesta",
                table: "Comprobantes");

            migrationBuilder.DropColumn(
                name: "SunatTicket",
                table: "Comprobantes");

            migrationBuilder.DropColumn(
                name: "TipoCambio",
                table: "Comprobantes");

            migrationBuilder.DropColumn(
                name: "XmlHashSha256",
                table: "Comprobantes");

            migrationBuilder.DropColumn(
                name: "XmlRutaRelativa",
                table: "Comprobantes");

            migrationBuilder.DropColumn(
                name: "CodigoTipoDocumentoSunat",
                table: "Clientes");
        }
    }
}
