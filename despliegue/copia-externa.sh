#!/bin/sh
# Copia semanal a mano de la base y las fotos a un disco externo, para tener un respaldo
# FUERA del servidor (los de despliegue/respaldos/ y los snapshots de Lightsail se pierden
# con la cuenta de AWS; pasó al cerrar la provisional). Pensado para correr cada lunes.
#
#   sh copia-externa.sh /ruta/al/disco-externo [nombre-proyecto-compose]
#
# Deja en el disco una carpeta «crm-copia-AAAAMMDD-HHMM» con:
#   - crm-AAAAMMDD-HHMM.dump   la base (pg_dump, verificado por el contenedor respaldo)
#   - datos-api.tgz           las fotos de las órdenes y las llaves de Data Protection
#
# SIN CIFRAR (decisión del 29/11): el disco guarda la base y las fotos en claro, así que
# el disco tiene que estar bajo control físico de Team Benavides. Para cifrar más adelante
# bastaría con envolver la carpeta en 7z/gpg; no se hace por ahora.
#
# Requisitos: el stack tiene que estar levantado (el contenedor «respaldo» en marcha). El
# script usa docker, así que funciona igual en el servidor Linux y en Docker Desktop.
# En Windows (Git Bash) anteponer MSYS_NO_PATHCONV=1 para que no transforme las rutas:
#   MSYS_NO_PATHCONV=1 sh copia-externa.sh /c/disco-externo
set -eu

DESTINO="${1:-}"
PROYECTO="${2:-crm-team-benavides}"

if [ -z "$DESTINO" ]; then
  echo "Uso: sh copia-externa.sh /ruta/al/disco-externo [nombre-proyecto-compose]" >&2
  exit 1
fi
if [ ! -d "$DESTINO" ]; then
  echo "No existe el directorio destino: $DESTINO" >&2
  exit 1
fi

# El script vive en despliegue/, junto al docker-compose.yml: se corre desde ahí.
cd "$(dirname "$0")"

VOLUMEN_FOTOS="${PROYECTO}_datos-api"
if ! docker volume inspect "$VOLUMEN_FOTOS" > /dev/null 2>&1; then
  echo "No se encuentra el volumen de fotos «$VOLUMEN_FOTOS». ¿Está levantado el stack?" >&2
  exit 1
fi

echo "1/4 · Copia fresca de la base (contenedor respaldo)..."
docker compose exec -T respaldo sh /respaldo.sh ahora

DUMP=$(ls -t respaldos/crm-*.dump 2>/dev/null | head -n 1)
if [ -z "$DUMP" ]; then
  echo "No se generó ninguna copia en respaldos/." >&2
  exit 1
fi

MARCA=$(date +%Y%m%d-%H%M)
CARPETA="$DESTINO/crm-copia-$MARCA"
mkdir -p "$CARPETA"

echo "2/4 · Copiando la base al disco externo..."
cp "$DUMP" "$CARPETA/"

echo "3/4 · Empaquetando las fotos y llaves (volumen $VOLUMEN_FOTOS)..."
# Un contenedor alpine monta el volumen y escribe el tar en el disco: portable y sin
# depender de la ruta interna del volumen (en Windows ni siquiera es accesible a mano).
docker run --rm \
  -v "$VOLUMEN_FOTOS":/datos:ro \
  -v "$CARPETA":/salida \
  alpine sh -c 'tar -czf /salida/datos-api.tgz -C /datos .'

echo "4/4 · Listo. En $CARPETA:"
ls -lh "$CARPETA"
echo "Guardar esta carpeta en el disco externo de Team Benavides."
