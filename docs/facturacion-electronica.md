# Facturación electrónica SUNAT

Facturador propio que emite directo a SUNAT (cambio de alcance aprobado el 27/11; responsable: Santiago). Team Benavides es **MEPECO**, no PRICO, y es emisor electrónico desde el 28/03/2019, así que puede enviar directo a SUNAT sin un OSE.

## Qué hay construido

| Paso | Estado | Contenido |
|---|---|---|
| 1 | Hecho | Entidades `EmisorElectronico`, `SerieComprobante` y `OutboxComprobante`; correlativo con bloqueo de fila; migración `AgregarFacturacionElectronica` |
| 2 | Hecho | XML UBL 2.1 de facturas y boletas, firma XML-DSig con el `.pfx`, ZIP, lectura del CDR y SUNAT simulado (Mock) |
| 3 | Hecho | Cliente SOAP de SUNAT (Beta y producción), comando `configurar-emisor` y endpoint `POST /api/comprobantes/{id}/emitir` |
| 4 | Pendiente | Resumen Diario de boletas, cola de envío con reintentos y emisión automática al registrar el comprobante |
| 5 | Pendiente | Notas de crédito y débito, y comunicación de baja |
| 6 | Pendiente | PDF con QR y pantallas en la web |
| 7 | Pendiente | Declaración en lote |

Todavía nada emite solo: el registro del comprobante en `VentaService` sigue igual que antes. En el servidor, `Facturacion:Modo` está en `Mock`.

## Modos

`Facturacion:Modo` elige a dónde se envía:

- `Mock` (por defecto): no sale nada a la red. Revisa el ZIP, el ID y la firma, y responde como SUNAT.
- `Beta`: el ambiente de pruebas de SUNAT. Lo emitido no tiene validez tributaria.
- `Produccion`: emite de verdad.

El ambiente del emisor (`EmisorElectronico.Ambiente`) tiene que coincidir con el modo. Si no coincide, no se envía nada, para que lo firmado como prueba no llegue a producción ni al revés.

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
- reenvío de una factura aceptada: Beta la vuelve a aceptar (no responde 1033 como producción).

La firma con RSA-SHA256 y el correlativo sin ceros a la izquierda (`F001-1`) quedaron confirmados. Una vez Beta respondió HTTP 401 sin SOAP; al repetir, aceptó. El sistema lo trata como «SUNAT no procesó» y deja el comprobante firmado para reintentar.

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
- Código 1033 («registrado previamente») cuenta como aceptado, así que reintentar es seguro.
- Al ser aceptado, la venta queda marcada como declarada (`Venta.Declarada`).
- Si el XML cambió en disco desde que se firmó, no se envía.
