# Despliegue

La plataforma corre en un solo servidor con Docker: Caddy recibe el HTTPS y sirve la web, la API atiende `/api` y PostgreSQL guarda los datos. Los archivos están en [despliegue/](../despliegue). Las copias diarias de la base se agregan en el paso siguiente.

| Archivo | Qué es |
|---|---|
| `despliegue/docker-compose.yml` | Los tres contenedores, sus volúmenes y la red interna. Solo Caddy publica puertos. |
| `despliegue/Dockerfile.api` | La API compilada. Tiene además una etapa que genera el script de migraciones. |
| `despliegue/Dockerfile.web` | La web compilada dentro de la imagen de Caddy. |
| `despliegue/Caddyfile` | HTTPS automático, `/api` hacia la API y el resto, la web. |
| `despliegue/.env.ejemplo` | Las variables del servidor, sin valores. Se copia como `.env`, que no se sube al repositorio. |
| `despliegue/actualizar.sh` | Pasa el servidor a un commit de `main`. Lo llama el workflow `.github/workflows/desplegar.yml`. |

## Servidor

**Desde el 30/11/2026 la plataforma está en línea** en `sistema.teambenavides.com`. Corre en **AWS Lightsail de 2 GB** (decidido el 21/10), en la cuenta de Team Benavides y en la región **us-east-2 (Ohio)**: 2 GB de memoria, 60 GB de disco SSD y 3 TB de transferencia al mes, por US$12 al mes más los snapshots. La instancia se creó con [infra/lightsail-terraform/](../infra/lightsail-terraform/). La IP fija y el número de cuenta no van en este repositorio, que es público.

**Por qué Ohio:** la cuenta se creó con el registro nuevo de AWS, que la deja como «proyecto» dentro de una organización administrada por AWS. Las políticas de esa organización (SCP) no se pueden editar y solo permiten crear recursos en us-east-2. En us-east-1, Lightsail solo deja hacer consultas, y un `terraform apply` falla con «explicit deny in a service control policy». Volver a us-east-1 exigiría activar las funciones avanzadas de la cuenta, un cambio que no se puede deshacer. Desde Arequipa la latencia es la misma.

La cuenta tiene la tarjeta y el RUC de Team Benavides; sin RUC, AWS suma el 18 % de IGV. Está en **plan de pago**: las cuentas creadas con el registro nuevo arrancan en el plan gratuito, y AWS cierra la cuenta cuando ese plan vence. En esa cuenta:

- Solo se crea Lightsail. La plataforma no usa EC2, ECS, ECR ni VPC, que se cobran aparte: en la cuenta provisional, unas pruebas olvidadas en esos servicios costaron más que el servidor.
- El trabajo diario se hace con un usuario que solo administra Lightsail. El usuario raíz queda para los pagos y la cuenta, con MFA y una contraseña que no se usa en ningún otro lado.
- Un presupuesto mensual avisa a un correo que alguien lee todos los días.

Antes, la plataforma corría en una cuenta provisional, que se cerró el 25/11. Ese mismo día se borró el registro A de `sistema`: si seguía apuntando a la IP vieja, AWS podía dársela a otro cliente y ese tercero podía sacar un certificado válido para el subdominio. La plataforma estuvo fuera de línea del 25/11 al 30/11, y el servidor nuevo arrancó con la base vacía (ver «Los datos de la cuenta cerrada»).

Medido el 21/10 en Docker, con los datos de desarrollo:

| Qué | Memoria |
|---|---|
| La plataforma corriendo: API, PostgreSQL, Caddy y copias | 220 MB |
| Compilar la imagen de la API | 1,24 GB de pico |
| Compilar la imagen de la web | 1,23 GB de pico |

Correr la plataforma sobra; compilar es lo justo, y las dos imágenes a la vez no entran. Por eso:
- Al preparar el servidor se crea un swap de 2 GB. Lo hace `preparar-servidor.sh`; a mano sería:

  ```
  sudo fallocate -l 2G /swapfile && sudo chmod 600 /swapfile && sudo mkswap /swapfile && sudo swapon /swapfile
  echo '/swapfile none swap sw 0 0' | sudo tee -a /etc/fstab
  ```

- Las imágenes se compilan de a una (`docker compose build api` y después `docker compose build caddy`), nunca con `up --build`, que las compila juntas.
- Al actualizar desde GitHub Actions, las imágenes se siguen compilando en el servidor. El 21/10, el primer despliegue completo tardó unos 2 minutos: migraciones, API y web.

El disco de 60 GB alcanza para años: el sistema, Docker y las imágenes ocupan unos 10 GB, y la base de un taller no pasa de 1 GB. Lo que crece son las fotos de las órdenes.

Por eso la web y la app achican cada foto antes de subirla, con la misma regla: lado mayor de 1920 px y JPEG al 80 %. La API rechaza las de más de 3 MB (`Almacenamiento:TamanioMaximoMb`). Probado el 21/10: una foto de 4000×3000 y 5,8 MB quedó guardada con 457 KB. A ese peso, 100 fotos al día suman unos 16 GB al año.

### Los datos de la cuenta cerrada

AWS guarda el servidor y sus snapshots 90 días desde el cierre y después los borra. Las copias de `pg_dump` estaban en el mismo disco, y no había copia fuera del servidor. Para sacar la base y las fotos hay que reabrir la cuenta: solo lo puede hacer el usuario raíz, desde la consola y sin saldo pendiente, y al reabrirla vuelve a cobrar todo lo que quede en ella. Con la cuenta abierta se sigue «Mudar a otro servidor» y después se vuelve a cerrar. **El 29/11 se decidió no rescatar nada y no reabrirla**: el servidor nuevo empezó con la base vacía, y AWS borra la cuenta provisional sola hacia el 23/02/2027.

## Primera vez en un servidor

Hace falta el servidor con Docker y el swap, el DNS del dominio apuntando a él y los puertos 80 y 443 abiertos. Los comandos se corren en `despliegue/`, salvo el del paso 3.

0. Crear la instancia de Lightsail (Ubuntu 24.04, plan de 2 GB) con [infra/lightsail-terraform/](../infra/lightsail-terraform/), que le pasa `despliegue/preparar-servidor.sh` como script de arranque, o desde la consola, con ese script pegado en «Agregar script de lanzamiento». En el primer arranque, el script crea el swap, instala Docker y Compose y clona `main` en `/opt/crm-team-benavides`. Cuando termina, `/var/log/cloud-init-output.log` dice «Servidor listo». En otro servidor se corre una vez con `sudo sh preparar-servidor.sh`. Lightsail corre el script con `sh` y no con `bash`, así que el script no usa nada propio de `bash`.
1. En `/opt/crm-team-benavides/despliegue`, crear el `.env`:

   ```
   cp .env.ejemplo .env
   ```

   Completar `DOMINIO`, `POSTGRES_PASSWORD` y `JWT_SECRET_KEY`. `DECOLECTA_TOKEN` es opcional: con él, el DNI y el RUC completan el nombre del cliente o proveedor; sin él, se escribe a mano. Las claves se generan con `openssl rand -hex 32` y `openssl rand -hex 48`, en el mismo servidor, para que nunca salgan de él.

   En un servidor recién creado conviene arrancar con `HSTS_SEGUNDOS=86400` (un día) y subirlo a un año cuando el HTTPS lleve unos días estable. Con un año desde el primer día, cualquier problema con el certificado deja el sitio bloqueado en los navegadores, sin forma de saltar el aviso.
2. Levantar solo la base:

   ```
   docker compose up -d db
   ```

3. Generar el script de migraciones desde la raíz del repositorio y revisarlo. La API no migra sola al arrancar.

   ```
   docker build -f despliegue/Dockerfile.api --target migraciones --output despliegue/migraciones .
   ```

4. Aplicarlo. El script se puede volver a correr: solo aplica las migraciones que faltan.

   ```
   docker compose exec -T db psql -U crm -d crm_teambenavides -v ON_ERROR_STOP=1 < migraciones/migraciones.sql
   ```

5. Crear el primer usuario de Gerencia (sección siguiente):

   ```
   docker compose run --rm api crear-gerencia
   ```

   `run` usa la imagen de la API y, si todavía no existe, la compila en ese momento. El 30/11 se compiló antes con `docker compose build api`.

6. Compilar las imágenes de a una y levantar todo:

   ```
   docker compose build api
   docker compose build caddy
   docker compose up -d
   ```

   `docker compose ps` tiene que mostrar los tres contenedores en `healthy` o `running`. La primera vez Caddy tarda unos segundos en obtener el certificado.

   Al arrancar, la API deja dos avisos que no son errores:
   - las llaves de Data Protection se guardan sin cifrar, lo que en un volumen del servidor es aceptable;
   - no encuentra un puerto HTTPS para redirigir. Lo provoca el chequeo de salud interno, que entra por HTTP; detrás de Caddy la API ya ve HTTPS.

7. Con la base vacía, la próxima orden sale como OS-000001. Antes de que el taller cree la primera, fijar la secuencia para que siga al talonario. Si la próxima es la N, se pone N−1; por ejemplo, para que la próxima sea la 950:

   ```
   docker compose exec -T db psql -U crm -d crm_teambenavides -c "SELECT setval('\"OrdenServicioNumeroSeq\"', 949, true);"
   ```

   Después se carga el catálogo de repuestos desde el importador de Excel de la web.

## Actualizar

Desde el 22/10, `main` es la rama de producción: tiene solo lo que ya salió o va a salir, y es la rama por defecto en GitHub. El trabajo del día sigue en `develop`. Sacar una versión lleva dos pasos:

1. Pasar `develop` a `main`:

   ```
   git push origin develop:main
   ```

   Solo avanza si `main` está detrás de `develop`, así que nunca pisa nada. Se lleva todo lo que haya en `develop` en ese momento.
2. En GitHub, **Actions → Desplegar → Run workflow** con la rama `main`. Un push no despliega nada por sí solo.

El workflow hace dos cosas:

1. Corre las pruebas del back, menos las de integración, y la verificación de la web: tipos generados, TypeScript, oxlint y vitest. Si alguna falla, no toca el servidor.
2. Entra al servidor por SSH y corre `despliegue/actualizar.sh` con ese commit. El script:
   - deja el repositorio del servidor en ese commit, que tiene que estar en `main` de GitHub;
   - si hay migraciones que la base todavía no tiene, las lista y para, salvo que se haya marcado «Aplicar migraciones»;
   - compila la imagen de la API y después la de la web, mientras la versión actual sigue atendiendo;
   - hace una copia de la base;
   - aplica las migraciones nuevas, si se pidió;
   - levanta los contenedores nuevos y espera a que queden sanos;
   - comprueba, a través de Caddy, que la web responde 200 y la API responde 401 sin sesión.

Al cambiar los contenedores, la web deja de responder unos segundos: conviene desplegar fuera del horario del taller. La base y los volúmenes no se tocan.

- **Migraciones:** antes de marcar la casilla, revisar en el commit el `Up()` de cada migración nueva, que aparece listada en el log del workflow.
- **Volver a una versión anterior:** correr el workflow con ese commit en «Commit». Esto sirve solo si entre las dos versiones no hubo migraciones. Si las hubo, la base no vuelve atrás sola: se restaura la copia que se hizo antes (sección siguiente).
- **Si se corta la conexión con GitHub:** el despliegue sigue en el servidor y una migración no queda a medias. El registro de cada despliegue queda en `~/despliegues/`.
- **Un despliegue a la vez:** GitHub pone en cola el siguiente, y el servidor además tiene un candado.
- **Arreglo urgente con trabajo a medias en `develop`:** el arreglo se hace en una rama que sale de `main`. Esa rama se une a `main`, se despliega y después se trae a `develop`.

Los logs de la API se ven con `docker compose logs -f api`, y los de Caddy con `docker compose logs -f caddy`. Docker los rota: guarda cinco archivos de 10 MB por contenedor.

### Configurar GitHub, una vez

- El workflow tiene que estar en la rama por defecto del repositorio, que es `main`. Si no, GitHub no muestra el botón «Run workflow».
- Los secretos van en Settings → Secrets and variables → Actions. El repositorio y los logs de sus workflows son públicos, así que la IP y la llave nunca van en el código:

  | Secreto | Qué es |
  |---|---|
  | `SERVIDOR_HOST` | La IP fija del servidor |
  | `SERVIDOR_SSH_CLAVE` | La llave privada que se usa solo para desplegar |
  | `SERVIDOR_SSH_HUELLA` | La huella del servidor: la línea que da `ssh-keyscan -t ed25519 IP`. Si el servidor cambia, ssh no se conecta. |

- En el servidor, la llave pública está en `~/.ssh/authorized_keys` con este prefijo, que la deja correr solo el script, sin terminal y sin reenvíos:

  ```
  restrict,command="sh /opt/crm-team-benavides/despliegue/actualizar.sh" ssh-ed25519 ... github-actions-desplegar
  ```

- **Para cambiar la llave:**
  1. Generar una nueva con `ssh-keygen -t ed25519 -N "" -C github-actions-desplegar -f llave`.
  2. Agregar `llave.pub` con ese prefijo.
  3. Reemplazar el secreto `SERVIDOR_SSH_CLAVE`.
  4. Borrar la línea de la llave anterior.

### Sin GitHub

En el servidor, desde `/opt/crm-team-benavides`:

```
git fetch origin main
sh despliegue/actualizar.sh $(git rev-parse origin/main)            # sin migraciones nuevas
sh despliegue/actualizar.sh $(git rev-parse origin/main) migrar     # aplicándolas
```

## Copias de la base

El contenedor `respaldo` hace una copia diaria con `pg_dump` a la hora `HORA_RESPALDO` de Perú (03:00 por defecto). La guarda en `despliegue/respaldos/` y borra las de más de `RETENCION_DIAS` días (14 por defecto). Al arrancar hace una copia si no hay ninguna de las últimas 24 horas.

- Cada copia se comprueba con `pg_restore --list` antes de darla por buena; una copia cortada a la mitad nunca queda con nombre de copia buena.
- Antes de copiar espera a que la base acepte conexiones, hasta 5 minutos. Al reiniciar el servidor, Docker levanta todos los contenedores a la vez y la base tarda en arrancar.
- Si una copia falla, se reintenta en una hora. `docker compose ps` muestra `respaldo` como `unhealthy` si la última copia tiene más de 26 horas.
- Una copia ya, por ejemplo antes de actualizar:

  ```
  docker compose exec respaldo sh /respaldo.sh ahora
  ```

### Restaurar una copia

Reemplaza la base entera por la copia elegida. Antes guarda la base como está, en `respaldos/antes-de-restaurar-*.dump`, por si la copia no era la correcta. Esas copias no se borran solas.

```
docker compose stop api
docker compose exec respaldo sh /respaldo.sh restaurar /respaldos/crm-AAAAMMDD-HHMM.dump
docker compose start api
```

Si la API sigue conectada a la base, el script no hace nada y lo avisa.

La copia también se puede restaurar fuera de Docker, en cualquier PostgreSQL 18:

```
createdb <base>
pg_restore --no-owner --no-privileges --exit-on-error -d <base> crm-AAAAMMDD-HHMM.dump
```

### Las fotos no están en esta copia

`pg_dump` copia la base, no los archivos. Las fotos de las órdenes viven en el volumen `datos-api`. En la cuenta provisional las cubrían los snapshots de Lightsail; en el servidor nuevo todavía no están activados (ver «Pendiente»), así que hoy solo las cubre la copia externa semanal. Si se restaura la base sola, las órdenes muestran fotos que ya no existen: pasó en el ensayo del 21/10. Para volver a una fecha hay que restaurar la base y las fotos de ese mismo día.

### Fuera del servidor

Una copia que vive solo en el servidor se pierde con él, y los snapshots de Lightsail se pierden con la cuenta de AWS: pasó al cerrar la cuenta provisional (ver «Los datos de la cuenta cerrada»). El plan es Cloudflare R2 cuando haya cuenta, con una sincronización incremental para que las fotos no se suban enteras cada vez.

Mientras tanto, la copia semanal se hace a mano con `despliegue/copia-externa.sh`, que deja en un disco externo la base (`pg_dump` verificado) y las fotos más las llaves de Data Protection (`datos-api.tgz`), en una carpeta con fecha:

```
sh despliegue/copia-externa.sh /ruta/al/disco-externo
```

Va **sin cifrar** (decisión del 29/11): el disco guarda la base y las fotos en claro, así que tiene que estar bajo control físico de Team Benavides. En Windows (Git Bash) se antepone `MSYS_NO_PATHCONV=1`. Para traer una copia desde otro servidor también sirve `scp`, como en la sección siguiente.

### Mudar a otro servidor

Pasa la base y las fotos de un servidor a otro, por ejemplo desde la cuenta cerrada. Se ensayó de punta a punta el 29/11 en Docker Desktop (copia con `copia-externa.sh` → restauración en un proyecto Compose aparte, con volúmenes nuevos, que hace de servidor nuevo): los datos quedaron idénticos, la foto y las llaves de Data Protection viajaron intactas, y el servidor nuevo respondió web 200, API 401 y `/api/health` 200. Aun así conviene repetirlo con los datos reales al mudar de verdad.

En el servidor viejo, desde `/opt/crm-team-benavides/despliegue`:

```
docker compose exec respaldo sh /respaldo.sh ahora
ls -lh respaldos/
sudo tar --numeric-owner -czf ~/datos-api.tgz -C /var/lib/docker/volumes/crm-team-benavides_datos-api/_data .
sudo cp respaldos/crm-AAAAMMDD-HHMM.dump ~/
sudo chown ubuntu ~/crm-*.dump ~/datos-api.tgz
```

`datos-api.tgz` lleva las fotos y las llaves de Data Protection. Desde la PC, bajar los dos archivos y guardarlos fuera de AWS:

```
scp -i ~/.ssh/LLAVE "ubuntu@IP-VIEJA:~/crm-*.dump" .
scp -i ~/.ssh/LLAVE ubuntu@IP-VIEJA:~/datos-api.tgz .
```

En el servidor nuevo se sigue «Primera vez en un servidor» con estos cambios:

1. Pasos 0 y 1 igual: el servidor y un `.env` con claves nuevas.
2. Crear en el DNS del dominio el registro A `sistema` con la IP nueva, y subir los dos archivos con `scp` a `~/` del servidor nuevo.
3. En vez del paso 2, levantar la base y el contenedor de copias, y restaurar:

   ```
   docker compose up -d db respaldo
   sudo cp ~/crm-AAAAMMDD-HHMM.dump respaldos/
   docker compose exec respaldo sh /respaldo.sh restaurar /respaldos/crm-AAAAMMDD-HHMM.dump
   ```

4. Pasos 3 y 4 igual: aplican solo las migraciones de `main` posteriores a la copia.
5. Sin el paso 5: los usuarios vienen en la copia.
6. En vez del paso 6, compilar, crear los contenedores sin arrancarlos, devolver las fotos y levantar todo:

   ```
   docker compose build api
   docker compose build caddy
   docker compose create
   sudo tar --numeric-owner -xzf ~/datos-api.tgz -C /var/lib/docker/volumes/crm-team-benavides_datos-api/_data
   docker compose up -d
   ```

7. En GitHub, cambiar `SERVIDOR_HOST` y `SERVIDOR_SSH_HUELLA`, y agregar la llave de despliegue en el servidor nuevo (ver «Configurar GitHub, una vez»).

## Ensayar en una PC

Con Docker Desktop, el mismo paquete corre en Windows:

- En el `.env`: `DOMINIO=localhost`, `HSTS_SEGUNDOS=0`, `PUERTO_HTTP=8080` y `PUERTO_HTTPS=8443`.
- Se entra por https://localhost:8443. El certificado lo emite Caddy y el navegador avisa que no lo conoce.
- El paso 4 usa `<`, que PowerShell no tiene: correrlo en Git Bash.
- `docker compose down -v` borra todo, incluida la base. Las copias de `despliegue/respaldos/` quedan en la PC y se borran a mano.

Se ensayó así el 20/10, siguiendo los pasos de arriba:
- las imágenes se construyeron sin errores;
- el script aplicó las 21 migraciones y una segunda corrida no cambió nada;
- `crear-gerencia` creó la cuenta y rechazó una segunda.

Con todo levantado:
- las 17 pantallas del menú cargaron sin errores;
- la API guardó la IP del usuario y no la de Caddy;
- el intento 11 del minuto recibió un 429;
- las llaves y las fotos siguieron ahí después de reiniciar la API;
- la plantilla de Excel se generó bien en Linux.

Las copias se ensayaron el mismo día:
- la primera salió al arrancar `respaldo` y otra salió sola a la hora programada;
- la retención borró una copia de hace 20 días y dejó la de 10, junto con las de antes de restaurar;
- con la API conectada, `restaurar` no hizo nada y lo avisó;
- con la API detenida, `restaurar` dejó en Docker una copia de la base de desarrollo idéntica a la original: las mismas filas en las 45 tablas;
- la web mostró esos datos sin errores;
- una copia hecha en Docker se restauró en el PostgreSQL de Windows con las mismas filas.

## Primer usuario de Gerencia

En producción la base nace sin usuarios: el usuario de desarrollo (`DevelopmentUser`) solo se crea en el entorno Development. El primero se crea con un comando de la misma API, sin levantar el servidor web:

```
docker compose run --rm api crear-gerencia                # con Docker
dotnet CRMTeamBenavides.Api.dll crear-gerencia            # sin Docker
```

- Pide correo, nombre completo y la contraseña dos veces. La contraseña no se muestra, así que no queda en el historial ni en variables.
- Usa la misma cadena de conexión que la API y deja creados los roles si todavía no estaban.
- Si ya hay un usuario de Gerencia activo, no crea otro y termina con código 1.

### Si Gerencia olvida su contraseña

No hay recuperación por correo, y solo Gerencia restablece contraseñas. Si la única cuenta de Gerencia pierde la suya:

```
docker compose run --rm api crear-gerencia --restablecer
```

Cambia la contraseña de un usuario de Gerencia activo, le quita el bloqueo por intentos fallidos y cierra sus sesiones abiertas. Al resto de usuarios Gerencia les restablece la contraseña desde Usuarios, y eso también les quita el bloqueo.

## Límites del inicio de sesión

| Límite | Valor | Qué responde la API |
|---|---|---|
| Por cuenta | 5 contraseñas fallidas bloquean la cuenta 15 minutos | 401 con el mismo mensaje que una contraseña incorrecta, para no revelar qué cuentas existen |
| Por IP | 10 inicios de sesión por minuto | 429 con el motivo y `Retry-After` |

Los valores están en `Configuration/SeguridadLogin.cs`. Todo el taller sale a internet por la misma IP: si 10 por minuto se queda corto, se sube ahí.

## Configuración de la API

En Docker, `docker-compose.yml` arma estas variables a partir del `.env`. Sin Docker van igual en variables de entorno, nunca en `appsettings.json`. En las variables, `__` reemplaza a `:`.

| Variable | Para qué |
|---|---|
| `ConnectionStrings__DefaultConnection` | La base de datos |
| `JwtSettings__SecretKey` | Firma de los tokens: al menos 32 caracteres al azar |
| `Proxy__RedesConfiables__0` | La red desde la que Caddy reenvía las peticiones, en notación CIDR. Sin esto la API no ve la IP real ni el HTTPS, y el límite por IP bloquearía a todos a la vez. De otras redes no se aceptan los encabezados `X-Forwarded-*`. |
| `DataProtection__RutaLlaves` | Carpeta, en un volumen, donde se guardan las llaves de Data Protection para que sigan después de reiniciar. Al arrancar, la API avisa que se guardan sin cifrar; en un volumen del servidor es aceptable. |
| `Almacenamiento__RutaBase` | Carpeta de las fotos de las órdenes, también en un volumen |
| `Notificaciones__*` | Avisos al teléfono por Firebase: ver [notificaciones.md](notificaciones.md) |
| `YamahaApi__Enabled` | Queda en `false` hasta tener las credenciales y la autorización para enviar a Yamaha |
| `YamahaApi__CodigoPuntoVenta` | Código del concesionario asignado por Yamaha (ej: `20455687765_1`) |
| `YamahaApi__NombreComercialPuntoVenta` | Nombre comercial con sede (ej: `Team Benavides`) |
| `YamahaApi__TipoPuntoVenta` | Tipo de punto de venta (fijo: `3S`) |
| `YamahaApi__VentasEndpointUrl` | URL del endpoint HTTP POST `ReceiveRetailVentas` |
| `YamahaApi__StockEndpointUrl` | URL del endpoint HTTP POST `ReceiveRetailStock` |
| `YamahaApi__ServicioTecnicoEndpointUrl` | URL del endpoint HTTP POST `ReceiveRetailServicioTecnico` |
| `YamahaApi__FunctionKey` | Clave secreta compartida de Azure Functions (`?code=...`) |
| `YamahaApi__*FunctionKey` | Claves específicas por servicio (`VentasFunctionKey`, `StockFunctionKey`, `ServicioTecnicoFunctionKey`) si son distintas de `FunctionKey` |
| `YamahaApi__HoraCierreStockPeru` | Hora local de Perú del cierre diario de Stock (por defecto `22:00`) |
| `YamahaApi__HoraLimiteRecuperacionStockPeru` | Hora límite de recuperación de la jornada anterior (por defecto `08:00`) |

## Pendiente

- **Snapshots de Lightsail:** la instancia nueva no tiene snapshots automáticos, así que hoy las fotos y las llaves de Data Protection solo se respaldan con la copia externa semanal (`copia-externa.sh`). Hay que activarlos en el módulo de Terraform.
- **HSTS:** el servidor arrancó el 30/11 con `HSTS_SEGUNDOS=86400`. Hay que subirlo a `31536000` cuando el HTTPS lleve unos días estable: se edita el `.env` y se corre `docker compose up -d caddy`.
- **Copia de la base y de las fotos fuera del servidor**, por ejemplo a Cloudflare R2.
