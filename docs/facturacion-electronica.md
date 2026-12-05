# Facturación electrónica SUNAT

Facturador propio que emite directo a SUNAT (cambio de alcance aprobado el 27/11; responsable: Santiago). Team Benavides es **MEPECO**, no PRICO, y es emisor electrónico desde el 28/03/2019, así que puede enviar directo a SUNAT sin un OSE.

## Qué hay construido

| Paso | Estado | Contenido |
|---|---|---|
| 1 | Hecho | Entidades `EmisorElectronico`, `SerieComprobante` y `OutboxComprobante`; correlativo con bloqueo de fila; migración `AgregarFacturacionElectronica` |
| 2 | Hecho | XML UBL 2.1 de facturas y boletas, firma XML-DSig con el `.pfx`, ZIP, lectura del CDR y SUNAT simulado (Mock) |
| 3 | Hecho | Cliente SOAP de SUNAT (Beta y producción), comando `configurar-emisor` y endpoint `POST /api/comprobantes/{id}/emitir` |
| 4 | Hecho | Emisión automática al registrar, cola de envío con reintentos, Resumen Diario de boletas con su ticket, anulación y avisos; migración `AgregarResumenDiario` |
| 5 | Hecho | Notas de crédito y débito (`sendBill`), comunicación de baja de facturas (`sendSummary`), anulación que emite la nota de crédito, y el extractor D-04C de Yamaha; migración `AgregarNotasYBajas` |
| 6 | Pendiente | PDF con QR y pantallas en la web |
| 7 | Pendiente | Declaración en lote |

La emisión automática está apagada (`Facturacion:EmisionAutomatica = false`): mientras siga así, registrar un comprobante funciona igual que antes. En el servidor, `Facturacion:Modo` está en `Mock`.

## Modos

`Facturacion:Modo` elige a dónde se envía:

- `Mock` (por defecto): no sale nada a la red. Revisa el ZIP, el ID y la firma, y responde como SUNAT.
- `Beta`: el ambiente de pruebas de SUNAT. Lo emitido no tiene validez tributaria.
- `Produccion`: emite de verdad.

El ambiente del emisor (`EmisorElectronico.Ambiente`) tiene que coincidir con el modo. Si no coincide, no se envía nada, para que lo firmado como prueba no llegue a producción ni al revés.

## Emisión automática (Paso 4)

Con `Facturacion:EmisionAutomatica = true` (`FACTURACION_EMISION_AUTOMATICA=true` en el `.env`):

- Solo se envía lo que se emite explícitamente como factura o boleta de **serie electrónica** (4 caracteres que empiezan con F o B). Las órdenes de servicio y las ventas sin comprobante no se envían, no consumen correlativo y quedan sin declarar.
- **Al registrar**, antes de guardar, se revisa lo que SUNAT rechazaría: factura sin RUC, boleta de más de S/ 700 sin documento, total que no cuadra o emisor sin configurar. Si falla, el comprobante no se registra y el usuario ve el motivo.
- El número de una serie electrónica lo pone el correlativo. El número escrito a mano queda solo para series de papel o contingencia, que no se envían.
- **Factura:** se firma y entra a la cola en la misma transacción. La venta no espera a SUNAT.
- **Boleta:** se firma y espera al Resumen Diario.

### Cola de envío

Un proceso de fondo (sin Hangfire) revisa la cola cada 10 segundos (`Facturacion:IntervaloColaSegundos`) y reserva cada trabajo con `FOR UPDATE SKIP LOCKED`. Trabajos:

| Trabajo | Qué hace |
|---|---|
| `EnviarFactura` | `sendBill`; guarda el CDR y, si es aceptada, declara la venta |
| `EnviarResumenBoletas` | `sendSummary`; guarda el ticket |
| `ConsultarTicket` | `getStatus`; con 98 («en proceso») vuelve a consultar al minuto, hasta 60 veces |
| `ConsultarCdr` | `getStatusCdr` (solo producción): consulta por serie y número para conciliar una factura que agotó los intentos sin respuesta concluyente |

Si un trabajo falla (sin respuesta, timeout, error 0100–1999 salvo 1033 o HTTP 401 de SUNAT), se reintenta a los 1, 2, 4, 8, 16 y 32 minutos, hasta 8 intentos (`Facturacion:MaxIntentosEnvio`), alrededor de hora y media en total. Después queda **Fallido** y Gerencia recibe un aviso en la campanita. Si SUNAT responde 1033, el envío queda **Fallido** de inmediato y Gerencia recibe un aviso para conciliar la posible colisión de serie y número.

### Resumen Diario

Cada hora y a las 23:30 (hora de Perú) se agrupan las boletas firmadas por fecha de emisión, en resúmenes `RC-AAAAMMDD-n` de hasta 500 líneas (`Facturacion:LineasMaximasResumen`). La n sale de `CorrelativosDiarios`, con fila bloqueada. Cada resumen se firma, se guarda y entra a la cola. El plazo de SUNAT es de 7 días calendario; si una boleta lleva 2 días sin aceptarse, Gerencia recibe un aviso (uno por día).

Si SUNAT rechaza un resumen, todas sus boletas quedan rechazadas con el motivo y Gerencia recibe un aviso. Vuelven a un resumen solo cuando se corrigen y se reemiten con `POST /api/comprobantes/{id}/emitir`, con el mismo número.

### Anulación

- Aceptado por SUNAT: la anulación procede de inmediato y emite una nota de crédito por anulación de la operación (catálogo 09, motivo 01), tanto para factura como para boleta. El comprobante original queda `Anulado` en el sistema pero sigue válido ante SUNAT hasta que la nota de crédito se acepte.
- Boleta en un resumen por enviar o con ticket pendiente: hay que esperar la respuesta de SUNAT.
- Factura en la cola sin enviar: se anula y sale de la cola.
- Comprobante que nunca se envió (modo Mock o emisión apagada): se anula sin nota de crédito, no hay nada que acreditar.
- Al anular la venta se reponen el stock y se revierten (desactivan) sus pagos.

## Notas de crédito/débito y comunicación de baja (Paso 5)

Son acciones de Gerencia (permiso `ventas.anular`), por estos endpoints:

- `POST /api/comprobantes/{id}/notas`: emite una nota sobre el comprobante `{id}` (que SUNAT ya aceptó). Cuerpo: `TipoNota` (`NotaCredito`/`NotaDebito`), `CodigoMotivo`, `Descripcion` opcional, `Serie` opcional, `Items` (para la nota de crédito 07) y `MontoDebito`/`DebitoGravado` (para la nota de débito).
- `POST /api/comprobantes/{id}/baja`: comunica la baja de la factura `{id}`. Cuerpo: `Motivo`.

**Notas de crédito** (catálogo 09): `01` anulación de la operación, `02` error en el RUC y `06` devolución total reproducen todas las líneas del comprobante; `07` devolución por ítem toma las líneas y cantidades indicadas, escaladas. **Notas de débito** (catálogo 10): `01` intereses por mora, `02` aumento en el valor y `03` penalidades, con una sola línea por el monto. Los descuentos (04, 05, 08, 09) y la corrección de crédito (13) quedan fuera hasta que el cliente los pida.

Una nota se vincula al comprobante afectado por `ComprobanteAfectadoId` (no tiene `VentaId`), congela sus líneas en `DetallesNota`, se firma y entra a la cola como una factura (`sendBill`). Las series por defecto son `FC01`/`BC01` (crédito) y `FD01` (débito); se pueden sembrar más. Tras aceptar la nota, el comprobante afectado sigue `Emitido`/`Aceptado`.

**Comunicación de baja** (solo facturas, dentro de 7 días calendario de la emisión; las boletas se anulan con nota de crédito): genera un lote `RA-AAAAMMDD-n` (XML `VoidedDocuments`) reutilizando `ResumenesDiarios` con la columna `Tipo` = `RA`, se firma y va por `sendSummary` como el Resumen Diario. La factura queda `BajaSolicitada` y, al aceptarse el ticket, `DadoDeBaja` y `Anulado`. Si SUNAT la rechaza, la factura vuelve a `Aceptado` (sigue vigente) y se avisa a Gerencia para emitir una nota de crédito.

El extractor **D-04C** de Yamaha proyecta las notas de crédito totales aceptadas como reversiones (montos negativos, `TipoDocumentoVenta = "NOTA DE CREDITO"`). `YamahaApi:NotaCreditoUsaNumeroOriginal` (por defecto `true`) elige si `NumeroComprobante` lleva el número del comprobante original o el de la nota; falta cerrar ese dato con YMDP. Las notas parciales (07) no se proyectan hasta acordar su mapeo.

### Seguimiento

`GET /api/facturacion/pendientes` (Gerencia, permiso `configuracion.editar`) lista los comprobantes y resúmenes que SUNAT todavía no aceptó, con el estado de la cola, los intentos y el último error. La pantalla llega en el Paso 6.

## Ambiente Beta

No se tramita nada: el servicio está abierto.

| Dato | Valor |
|---|---|
| Endpoint | `https://e-beta.sunat.gob.pe/ol-ti-itcpfegem-beta/billService` |
| Usuario | RUC del emisor seguido de `MODDATOS` (`20455687765MODDATOS`) |
| Clave | `MODDATOS` |
| Certificado | No hace falta uno registrado en SUNAT: sirve el autofirmado que genera `configurar-emisor --certificado-prueba` |

En modo Beta el sistema arma el usuario y la clave solo. SUNAT pide no usar Beta para pruebas de estrés. La consulta de CDR (`billConsultService`) existe solo en producción.

Probado contra Beta el 30/11/2026, con el RUC de Team Benavides y un certificado autofirmado:

- factura gravada con repuesto y mano de obra: aceptada;
- factura con exonerado, inafecto y línea gratuita: aceptada;
- boleta con DNI: aceptada;
- boleta sin documento (cliente «varios», código `-`): aceptada;
- XML alterado después de firmar: rechazado con 2335;
- reenvío de una factura aceptada: a veces Beta la vuelve a aceptar y a veces responde HTTP 401 sin SOAP (producción responde 1033).

La firma con RSA-SHA256 y el correlativo sin ceros a la izquierda (`F001-1`) quedaron confirmados. Beta también responde HTTP 401 «Authorization Required» cuando recibe varios envíos a la vez. El sistema trata el 401 como «SUNAT no procesó» y deja el comprobante firmado para reintentar.

Resumen Diario, probado el 01/12/2026:

- la primera versión fue rechazada al enviarla con 2992 («Tasa del tributo faltante para código 1000»): cada línea necesita la tasa del IGV (`cbc:Percent`). Con la tasa, SUNAT aceptó el envío y devolvió el ticket;
- `getStatus` no se pudo validar: ese día Beta respondía `Server.200 — Failed to establish a backside connection` a los 63 segundos, incluso con un ticket inventado. Es una falla del servidor de SUNAT; el sistema la reintenta. Falta repetir `Beta_ResumenDiarioDeBoletas` cuando Beta se recupere.

Si una factura queda fallida después de los reintentos, en producción la cola pregunta a SUNAT con `getStatusCdr` si la tiene, por si la respuesta se perdió. Si la encuentra, la marca aceptada y declara la venta.

### Probar en Beta desde la PC

1. Aplicar la migración pendiente a la base local: `dotnet ef database update` en `src/CRMTeamBenavides.Api`.
2. Configurar el modo y una contraseña para el certificado de prueba:

   ```
   dotnet user-secrets set "Facturacion:Modo" "Beta"
   dotnet user-secrets set "Facturacion:CertificadoPassword" "<una clave cualquiera>"
   ```

3. Dar de alta el emisor con un certificado de prueba:

   ```
   dotnet run -- configurar-emisor --ruc 20455687765 --razon-social "TEAM BENAVIDES S.R.L." \
     --direccion "CAL. VILLA HERMOZA NRO. 128 BAR. CERRITO LOS ALVAREZ, CERRO COLORADO - AREQUIPA - AREQUIPA" \
     --ubigeo 040104 --establecimiento 0000 --ambiente Beta --certificado-prueba
   ```

4. Levantar la API y, con un usuario de Gerencia, llamar a `POST /api/comprobantes/{id}/emitir` con el id de un comprobante. Firma si hace falta y envía. En Beta también acepta boletas, para validar su XML; en producción las boletas irán por Resumen Diario.

Los archivos quedan en `src/CRMTeamBenavides.Api/comprobantes-electronicos/` y el certificado en `src/CRMTeamBenavides.Api/certificados/`. Las dos carpetas están en `.gitignore`.

Las pruebas automáticas contra Beta se omiten por defecto. Para correrlas:

```
SUNAT_BETA=1 dotnet test tests/CRMTeamBenavides.Api.Tests --filter "FullyQualifiedName~Beta_"
```

## Producción

### Lo que tiene que hacer el cliente

1. **Certificado digital** (`.pfx`) a nombre de TEAM BENAVIDES S.R.L., de un proveedor acreditado, con su contraseña.
2. **Registrar ese certificado en SUNAT Operaciones en Línea** y afiliarse al SEE – Del Contribuyente. Confirmar con el contador si les piden homologación.
3. **Clave SOL**: se usa la del usuario principal (decisión del 30/11). Va solo en el `.env` del servidor, nunca en el repositorio ni en el chat.
4. **Series**: como ya emiten electrónicamente desde 2019, confirmar qué series usan hoy. O se continúa su numeración (`NumeroInicial` de `SerieComprobante`) o se usan series nuevas, para no repetir números.
5. **Detracción**: confirmar con el contador qué servicios están sujetos a detracción, el porcentaje y la cuenta del Banco de la Nación. Hoy todo sale como venta interna normal (`0101`).
6. **Factura al crédito**: hoy se rechaza porque faltan las cuotas.

### Configuración en el servidor

En el `.env` del servidor:

```
FACTURACION_MODO=Produccion
FACTURACION_CERTIFICADO_PASSWORD=<contraseña del .pfx>
FACTURACION_CLAVE_SOL=<clave SOL>
```

Alta del emisor con el certificado real. El `.pfx` se monta solo para el comando, y queda copiado en `/datos/certificados`, dentro del volumen que entra en la copia externa:

```
docker compose run --rm -v /ruta/al/certificado.pfx:/tmp/certificado.pfx:ro api configurar-emisor \
  --ruc 20455687765 --razon-social "TEAM BENAVIDES S.R.L." --direccion "..." --ubigeo 040104 \
  --ambiente Produccion --usuario-sol <USUARIO SOL> --certificado /tmp/certificado.pfx
```

Sin `--certificado` ni `--certificado-prueba`, el comando actualiza los datos y conserva el certificado anterior.

El XML firmado y el CDR quedan en `/datos/comprobantes/{RUC}/{año}/{mes}/`, con su ruta y su SHA-256 en la tabla `Comprobantes`.

## Reglas que aplica el sistema

- Factura: el cliente tiene que tener RUC. Boleta de más de S/ 700: el cliente tiene que tener documento.
- La serie tiene 4 caracteres y empieza con F (factura) o B (boleta). El total tiene que cuadrar con las líneas.
- Rechazado no quema el número: se corrige y se vuelve a firmar con el mismo serie-número.
- El código 1033 («registrado previamente con otros datos») requiere conciliación manual en SUNAT por una posible colisión de serie y número. El comprobante conserva su estado y la venta queda sin declarar por este envío.
- Al ser aceptado, la venta queda marcada como declarada (`Venta.Declarada`).
- Si el XML cambió en disco desde que se firmó, no se envía.
