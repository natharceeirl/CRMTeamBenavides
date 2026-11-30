# Reparto de módulos — pedidos de la reunión del 27/11

Acuerdo de trabajo para los cinco pedidos de la reunión del 27/11/2026. El criterio
ya **no es back/front**: se reparte **por módulo completo**, y cada dueño hace su
backend, su web y lo que toque en la app, de punta a punta. Así no se pisan archivos,
endpoints ni migraciones.

- **Santiago** toma el facturador (y con él, toda la zona de Ventas/Comprobantes).
- **Paolo** toma WhatsApp, compras Yamaha y la fecha de ingreso editable.

> **Cambio de alcance.** La emisión electrónica ante SUNAT estaba *fuera de alcance*.
> En la reunión del 27/11 el cliente **aprobó el desarrollo propio del facturador**,
> que emitirá directo a SUNAT. Queda registrado como cambio de alcance.

## Módulos y dueños

| Módulo | Dueño | Dónde vive |
|---|---|---|
| Facturación electrónica + Comprobantes + Declaración | **Santiago** | `Features/Ventas` (+ nuevo `Features/Facturacion` y `Services/Facturacion`), entidad `Comprobante`/`Venta`; web `VentasPage`, `api/ventas.ts` |
| WhatsApp Business (consola de atención) | **Paolo** | `Features/WhatsApp`, `Services/WhatsApp`; web página nueva + `api/whatsapp.ts`; app opcional |
| Compras — solo Yamaha | **Paolo** | `Features/Compras`, `Services/CompraService`; web `ComprasPage`, `NuevaCompraPage` |
| Órdenes — fecha de ingreso editable | **Paolo** | `Features/OrdenesServicio`, `OrdenServicioService`; web `NuevaOrdenPage`, `OrdenDetallePage`, `api/ordenes.ts` |

Santiago es el único que toca Ventas/Comprobante; los tres módulos de Paolo están en
carpetas separadas y no entran ahí. Sin solapamiento de dominio.

## Qué hace cada uno

### Santiago — Facturación electrónica + Comprobantes + Declaración

- **Facturador propio que emite directo a SUNAT:** XML UBL 2.1 de factura, boleta y
  notas de crédito/débito; firma digital con certificado; envío a los web services del
  SEE-SUNAT; lectura del CDR y estados (aceptado/rechazado/observado) con reintentos;
  correlativo por serie y **cola/outbox por el volumen alto** (mismo patrón que
  `OutboxMensajeWhatsApp`).
- Extender `Comprobante` (XML, CDR, hash, estado SUNAT, datos de NC/ND); emitir desde la
  venta; PDF; anular con nota de crédito.
- **«No declarados»:** el flag `Venta.Declarada`, el filtro y el endpoint por venta ya
  existen (migración `AgregarDeclaracionVentas`, 13/11). Falta la **declaración en lote**
  (seleccionar/agrupar y declarar a fin de mes) + la UI. Se define con el cliente si queda
  manual o se liga a la emisión.

### Paolo — WhatsApp Business (consola de atención)

- **Ya hecho (backend):** conversaciones con modo Bot/Humano y agente asignado, mensajes
  entrantes/salientes, outbox idempotente, webhook con firma, proveedor Meta real + mock,
  auto-responder IA y ventana de 24 h.
- **Falta:** la **página web de bandeja + chat** para que el asesor responda leads, se
  derive de bot a humano y responda **desde el mismo número**; app opcional. El alta en
  Meta (número/WABA/plantillas) la gestiona el Ingeniero → se avanza contra el **mock**.

### Paolo — Compras «solo Yamaha»

- **Ya hecho:** módulo de compras completo para todos los proveedores.
- **Falta:** acotar/filtrar a productos Yamaha. La regla para distinguirlos ya está
  diseñada en la integración v3 (decisión **D-07**: `Marca` null o «YAMAHA» + código
  `^[A-Za-z0-9-]+$`). Depende de que el cliente aclare el alcance exacto (ver preguntas);
  según la respuesta puede necesitar migración en `Producto` → se coordina antes.

### Paolo — Órdenes: fecha de ingreso editable

- **Estado:** `FechaIngreso` ya existe en la entidad, pero al crear se fuerza a «ahora» y
  no se toma del request (`OrdenServicioService.cs:350`).
- **Falta:** aceptar `FechaIngreso` al crear y al editar, persistirla, validar (no futura y
  coherente con apertura/salida), **auditar** el cambio y poner el campo en el formulario
  web. Sin migración (la columna ya existe).

## Reglas de patrón (las que ya están en el repo)

### Backend

- Un módulo = `Features/<Área>/` con `<Área>Endpoints.cs` (clase estática,
  `Map…Endpoints(this IEndpointRouteBuilder)`, `MapGroup("/api/…").RequireAuthorization()`,
  cada ruta con `.RequireAuthorization(PermisosDefinidos.X)` y `.WithName(...)`) y
  `<Área>Contracts.cs` (records `…Request`/`…Response`/`…Dto`). Lógica en `Services/` con su
  interfaz `I<X>Service`.
- Reglas y permisos **solo en el backend**. Dominio en español, ids `Guid`, `BaseEntity`
  con auditoría y `Activo`. Montos `numeric(12,2)`, tipo de cambio `numeric(10,4)`. Estados
  y tipos como enum o catálogo, nunca texto libre.
- Stock siempre con `FOR UPDATE` de `InventarioService`; correlativos con secuencia o fila
  bloqueada, nunca `MAX()+1`; ventas e inventario en transacción.
- Permiso nuevo = constante `area.accion` en `Configuration/Autorizacion/Permisos.cs` **y**
  alta en `Data/Seed/RolSeeder.cs`. Secretos en `user-secrets`, nunca en `appsettings.json`.

### Front / UI-UX (lo que toque front sigue lo ya desarrollado)

- Color y tipografía **solo** desde `src/theme/tokens.ts` (Space Grotesk títulos, IBM Plex
  Sans texto, acento rojo, barra lateral negra). Nunca en el componente. Sin modo oscuro.
- Ant Design + tema de `antdTheme.ts`; datos con TanStack Query; formularios con React Hook
  Form + Zod.
- Los tipos de la API **no se editan a mano**: si cambia un contrato, `npm run tipos:generar`
  y commitear `src/api/generado/contratos.ts` con el cambio. Antes de subir, `npm run verificar`
  (tipos al día + TypeScript + lint sin avisos + pruebas).
- Un módulo de API por área en `src/api/<área>.ts` (hooks Query/Mutation, `solicitar`,
  `avisoSegun`, claves de caché). Una pantalla por ruta en `src/pages`. Pruebas con
  `src/test/pantalla.tsx` (`montar`, `apiFalsa`, `usuarioConSesion`), buscando por
  rol/texto/etiqueta.

### App (si toca)

Misma API, sin reglas propias. `lib/api` (Dio), `lib/pantallas`, `lib/rutas.dart`
(go_router + guardia), marca en `lib/tema.dart`.

### Archivos compartidos — para no pisarnos

- `ApplicationDbContextModelSnapshot.cs`, `ApplicationDbContext.cs`, `Permisos.cs`,
  `RolSeeder.cs`, `Program.cs` y el `contratos.ts` generado los tocan los dos.
- **Una migración pendiente a la vez:** quien va a generar una avisa en el cierre diario y
  hace `git pull` antes. Nombre en español y descriptivo (como `AgregarComprasYProveedores`).
  En producción se aplica con script idempotente; la API no migra sola.
- Commits chicos y **que compilen/pasen pruebas** en `develop` (al sacar versión,
  `develop`→`main` se lleva todo).

### Pendientes externos (no bloquean)

El alta de WhatsApp en Meta y el certificado/condición de emisor de SUNAT los gestiona el
Ingeniero; se avanza con mock y en `develop`.

## Preguntas abiertas para el cliente

**Facturador (desarrollo propio, emite directo a SUNAT)**
- ¿Confirman emisión directa a SUNAT de facturas, boletas y sus notas de crédito/débito?
- ¿La empresa es Principal Contribuyente (PRICO)? Define si deben emitir por un OSE.
- ¿Tienen certificado digital vigente y la condición de emisor electrónico activada, o
  entra en el trámite? ¿Quién lo hace?
- ¿Qué series y numeración usan hoy, para continuarlas?
- Volumen de comprobantes por día/mes (nos dijeron «alto»; falta el número).
- ¿Cómo manejan hoy una nota de crédito (anulación/devolución)?

**WhatsApp Business**
- ¿Qué número y ya está como WhatsApp Business / cuenta de Meta?
- ¿Quiénes responden como asesores y desde dónde (web, app o ambas)?
- ¿Habrá mensajes salientes/proactivos (requieren plantillas de Meta) o solo responder?
- ¿Quién asume los costos de Meta/proveedor?

**Compras «solo Yamaha»**
- ¿Significa (a) compra que solo permite elegir repuestos Yamaha, (b) un pedido de compra a
  Yamaha (¿es lo mismo que «pedidos a Lima»?), o (c) preparar lo que se reporta a Yamaha?
- ¿Cómo distinguen hoy un producto Yamaha de uno de otra marca?

**Fecha de ingreso editable**
- ¿Quién puede cambiarla y hasta qué estado de la orden? ¿Se registra el motivo?

**«No declarados» (declarar a fin de mes)**
- ¿Por venta/comprobante o por producto/ítem? ¿Se agrupa por mes calendario? ¿Quién declara?
- Con el facturador propio, ¿«declarado» pasa a ser automático o sigue siendo marca manual
  para otro caso (p. ej. ventas sin comprobante que se regularizan a fin de mes)?
