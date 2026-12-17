using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CRMTeamBenavides.Api.Migrations
{
    /// <inheritdoc />
    public partial class AgregarDescuentoGlobal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CodigoDescuentoSunat",
                table: "Ventas",
                type: "character varying(2)",
                maxLength: 2,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "DescuentoAplicadoPorId",
                table: "Ventas",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "FactorDescuentoSunat",
                table: "Ventas",
                type: "numeric(10,5)",
                precision: 10,
                scale: 5,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "FechaDescuento",
                table: "Ventas",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "MontoDescuento",
                table: "Ventas",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "MontoDescuentoBase",
                table: "Ventas",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "MontoDescuentoIgv",
                table: "Ventas",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "MotivoDescuento",
                table: "Ventas",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PorcentajeIgvDescuento",
                table: "Ventas",
                type: "numeric(5,2)",
                precision: 5,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "SubtotalGravadoBruto",
                table: "Ventas",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TipoDescuento",
                table: "Ventas",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Ninguno");

            migrationBuilder.AddColumn<decimal>(
                name: "ValorDescuento",
                table: "Ventas",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CodigoDescuentoSunat",
                table: "Comprobantes",
                type: "character varying(2)",
                maxLength: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "FactorDescuentoSunat",
                table: "Comprobantes",
                type: "numeric(10,5)",
                precision: 10,
                scale: 5,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "MontoDescuentoBase",
                table: "Comprobantes",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "MontoDescuentoGlobal",
                table: "Comprobantes",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "MontoDescuentoIgv",
                table: "Comprobantes",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "MotivoDescuento",
                table: "Comprobantes",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "SubtotalGravadoBruto",
                table: "Comprobantes",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Ventas_DescuentoAplicadoPorId",
                table: "Ventas",
                column: "DescuentoAplicadoPorId");

            migrationBuilder.AddForeignKey(
                name: "FK_Ventas_Usuarios_DescuentoAplicadoPorId",
                table: "Ventas",
                column: "DescuentoAplicadoPorId",
                principalTable: "Usuarios",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Ventas_Usuarios_DescuentoAplicadoPorId",
                table: "Ventas");

            migrationBuilder.DropIndex(
                name: "IX_Ventas_DescuentoAplicadoPorId",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "CodigoDescuentoSunat",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "DescuentoAplicadoPorId",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "FactorDescuentoSunat",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "FechaDescuento",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "MontoDescuento",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "MontoDescuentoBase",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "MontoDescuentoIgv",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "MotivoDescuento",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "PorcentajeIgvDescuento",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "SubtotalGravadoBruto",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "TipoDescuento",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "ValorDescuento",
                table: "Ventas");

            migrationBuilder.DropColumn(
                name: "CodigoDescuentoSunat",
                table: "Comprobantes");

            migrationBuilder.DropColumn(
                name: "FactorDescuentoSunat",
                table: "Comprobantes");

            migrationBuilder.DropColumn(
                name: "MontoDescuentoBase",
                table: "Comprobantes");

            migrationBuilder.DropColumn(
                name: "MontoDescuentoGlobal",
                table: "Comprobantes");

            migrationBuilder.DropColumn(
                name: "MontoDescuentoIgv",
                table: "Comprobantes");

            migrationBuilder.DropColumn(
                name: "MotivoDescuento",
                table: "Comprobantes");

            migrationBuilder.DropColumn(
                name: "SubtotalGravadoBruto",
                table: "Comprobantes");
        }
    }
}
