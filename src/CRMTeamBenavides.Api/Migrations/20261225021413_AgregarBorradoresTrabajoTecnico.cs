using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CRMTeamBenavides.Api.Migrations
{
    /// <inheritdoc />
    public partial class AgregarBorradoresTrabajoTecnico : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BorradoresTrabajoOrden",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OrdenServicioId = table.Column<Guid>(type: "uuid", nullable: false),
                    TecnicoAutorId = table.Column<Guid>(type: "uuid", nullable: false),
                    NumeroSecuencia = table.Column<int>(type: "integer", nullable: false),
                    Titulo = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ObservacionesTecnicas = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    Estado = table.Column<int>(type: "integer", nullable: false),
                    FechaEnvioRevision = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UsuarioEnvioId = table.Column<Guid>(type: "uuid", nullable: true),
                    FechaRevision = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UsuarioRevisorId = table.Column<Guid>(type: "uuid", nullable: true),
                    MotivoRevision = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    FechaCreacion = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    FechaModificacion = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreadoPorId = table.Column<Guid>(type: "uuid", nullable: true),
                    ModificadoPorId = table.Column<Guid>(type: "uuid", nullable: true),
                    Activo = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BorradoresTrabajoOrden", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BorradoresTrabajoOrden_OrdenesServicio_OrdenServicioId",
                        column: x => x.OrdenServicioId,
                        principalTable: "OrdenesServicio",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BorradoresTrabajoOrden_Usuarios_TecnicoAutorId",
                        column: x => x.TecnicoAutorId,
                        principalTable: "Usuarios",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_BorradoresTrabajoOrden_Usuarios_UsuarioEnvioId",
                        column: x => x.UsuarioEnvioId,
                        principalTable: "Usuarios",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_BorradoresTrabajoOrden_Usuarios_UsuarioRevisorId",
                        column: x => x.UsuarioRevisorId,
                        principalTable: "Usuarios",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "HistorialBorradoresTrabajoOrden",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    BorradorTrabajoOrdenId = table.Column<Guid>(type: "uuid", nullable: false),
                    Accion = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    EstadoAnterior = table.Column<int>(type: "integer", nullable: true),
                    EstadoNuevo = table.Column<int>(type: "integer", nullable: false),
                    UsuarioId = table.Column<Guid>(type: "uuid", nullable: true),
                    Fecha = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Observaciones = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    DetalleJson = table.Column<string>(type: "text", nullable: true),
                    FechaCreacion = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    FechaModificacion = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreadoPorId = table.Column<Guid>(type: "uuid", nullable: true),
                    ModificadoPorId = table.Column<Guid>(type: "uuid", nullable: true),
                    Activo = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_HistorialBorradoresTrabajoOrden", x => x.Id);
                    table.ForeignKey(
                        name: "FK_HistorialBorradoresTrabajoOrden_BorradoresTrabajoOrden_Borr~",
                        column: x => x.BorradorTrabajoOrdenId,
                        principalTable: "BorradoresTrabajoOrden",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_HistorialBorradoresTrabajoOrden_Usuarios_UsuarioId",
                        column: x => x.UsuarioId,
                        principalTable: "Usuarios",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "ItemsBorradorTrabajoOrden",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    BorradorTrabajoOrdenId = table.Column<Guid>(type: "uuid", nullable: false),
                    Orden = table.Column<int>(type: "integer", nullable: false),
                    TipoConcepto = table.Column<int>(type: "integer", nullable: false),
                    ProductoId = table.Column<Guid>(type: "uuid", nullable: true),
                    ServicioId = table.Column<Guid>(type: "uuid", nullable: true),
                    Descripcion = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Cantidad = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                    UnidadMedida = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Observaciones = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    RequiereRevisionPrecio = table.Column<bool>(type: "boolean", nullable: false),
                    PrecioActualReferencia = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: true),
                    PrecioSugerido = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: true),
                    MotivoRevisionPrecio = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    PrecioRevisado = table.Column<bool>(type: "boolean", nullable: false),
                    PrecioRevisadoPorId = table.Column<Guid>(type: "uuid", nullable: true),
                    FechaPrecioRevisado = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ObservacionRevisionPrecio = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    EstadoAplicacion = table.Column<int>(type: "integer", nullable: false),
                    DetalleServicioGeneradoId = table.Column<Guid>(type: "uuid", nullable: true),
                    AplicadoPorId = table.Column<Guid>(type: "uuid", nullable: true),
                    FechaAplicacion = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    FechaCreacion = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    FechaModificacion = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreadoPorId = table.Column<Guid>(type: "uuid", nullable: true),
                    ModificadoPorId = table.Column<Guid>(type: "uuid", nullable: true),
                    Activo = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ItemsBorradorTrabajoOrden", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ItemsBorradorTrabajoOrden_BorradoresTrabajoOrden_BorradorTr~",
                        column: x => x.BorradorTrabajoOrdenId,
                        principalTable: "BorradoresTrabajoOrden",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ItemsBorradorTrabajoOrden_DetallesServicio_DetalleServicioG~",
                        column: x => x.DetalleServicioGeneradoId,
                        principalTable: "DetallesServicio",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_ItemsBorradorTrabajoOrden_Productos_ProductoId",
                        column: x => x.ProductoId,
                        principalTable: "Productos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_ItemsBorradorTrabajoOrden_Servicios_ServicioId",
                        column: x => x.ServicioId,
                        principalTable: "Servicios",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_ItemsBorradorTrabajoOrden_Usuarios_AplicadoPorId",
                        column: x => x.AplicadoPorId,
                        principalTable: "Usuarios",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_ItemsBorradorTrabajoOrden_Usuarios_PrecioRevisadoPorId",
                        column: x => x.PrecioRevisadoPorId,
                        principalTable: "Usuarios",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BorradoresTrabajoOrden_Estado_FechaEnvioRevision",
                table: "BorradoresTrabajoOrden",
                columns: new[] { "Estado", "FechaEnvioRevision" });

            migrationBuilder.CreateIndex(
                name: "IX_BorradoresTrabajoOrden_OrdenServicioId_Activo",
                table: "BorradoresTrabajoOrden",
                columns: new[] { "OrdenServicioId", "Activo" });

            migrationBuilder.CreateIndex(
                name: "IX_BorradoresTrabajoOrden_OrdenServicioId_NumeroSecuencia",
                table: "BorradoresTrabajoOrden",
                columns: new[] { "OrdenServicioId", "NumeroSecuencia" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BorradoresTrabajoOrden_TecnicoAutorId_Estado_Activo",
                table: "BorradoresTrabajoOrden",
                columns: new[] { "TecnicoAutorId", "Estado", "Activo" });

            migrationBuilder.CreateIndex(
                name: "IX_BorradoresTrabajoOrden_UsuarioEnvioId",
                table: "BorradoresTrabajoOrden",
                column: "UsuarioEnvioId");

            migrationBuilder.CreateIndex(
                name: "IX_BorradoresTrabajoOrden_UsuarioRevisorId",
                table: "BorradoresTrabajoOrden",
                column: "UsuarioRevisorId");

            migrationBuilder.CreateIndex(
                name: "IX_HistorialBorradoresTrabajoOrden_BorradorTrabajoOrdenId_Fecha",
                table: "HistorialBorradoresTrabajoOrden",
                columns: new[] { "BorradorTrabajoOrdenId", "Fecha" });

            migrationBuilder.CreateIndex(
                name: "IX_HistorialBorradoresTrabajoOrden_UsuarioId",
                table: "HistorialBorradoresTrabajoOrden",
                column: "UsuarioId");

            migrationBuilder.CreateIndex(
                name: "IX_ItemsBorradorTrabajoOrden_AplicadoPorId",
                table: "ItemsBorradorTrabajoOrden",
                column: "AplicadoPorId");

            migrationBuilder.CreateIndex(
                name: "IX_ItemsBorradorTrabajoOrden_BorradorTrabajoOrdenId",
                table: "ItemsBorradorTrabajoOrden",
                column: "BorradorTrabajoOrdenId");

            migrationBuilder.CreateIndex(
                name: "IX_ItemsBorradorTrabajoOrden_DetalleServicioGeneradoId",
                table: "ItemsBorradorTrabajoOrden",
                column: "DetalleServicioGeneradoId",
                unique: true,
                filter: "\"DetalleServicioGeneradoId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ItemsBorradorTrabajoOrden_PrecioRevisadoPorId",
                table: "ItemsBorradorTrabajoOrden",
                column: "PrecioRevisadoPorId");

            migrationBuilder.CreateIndex(
                name: "IX_ItemsBorradorTrabajoOrden_ProductoId",
                table: "ItemsBorradorTrabajoOrden",
                column: "ProductoId");

            migrationBuilder.CreateIndex(
                name: "IX_ItemsBorradorTrabajoOrden_RequiereRevisionPrecio",
                table: "ItemsBorradorTrabajoOrden",
                column: "RequiereRevisionPrecio");

            migrationBuilder.CreateIndex(
                name: "IX_ItemsBorradorTrabajoOrden_ServicioId",
                table: "ItemsBorradorTrabajoOrden",
                column: "ServicioId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "HistorialBorradoresTrabajoOrden");

            migrationBuilder.DropTable(
                name: "ItemsBorradorTrabajoOrden");

            migrationBuilder.DropTable(
                name: "BorradoresTrabajoOrden");
        }
    }
}
