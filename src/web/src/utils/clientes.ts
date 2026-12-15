import type { ClienteResponse } from '../api/tipos'

export type ClienteIdentificable = Pick<
  ClienteResponse,
  'id' | 'nombreCompleto' | 'numeroDocumento' | 'documentoIdentidad' | 'tipoDocumento' | 'razonSocial' | 'telefono'
>

/** Devuelve el número de documento (DNI/RUC/etc.) si el cliente tiene uno registrado. */
export function documentoCliente(cliente: Partial<ClienteIdentificable>): string | null {
  const doc = cliente.numeroDocumento?.trim() || cliente.documentoIdentidad?.trim() || ''
  return doc.length > 0 ? doc : null
}

/**
 * Etiqueta legible y distinguible para selectores de clientes.
 * Si el cliente tiene documento, lo muestra junto al nombre (ej. "Juan Pérez · DNI 45891234")
 * para diferenciar clientes con nombres similares; si no tiene documento, devuelve solo el nombre.
 */
export function etiquetaCliente(cliente: Partial<ClienteIdentificable> & { nombreCompleto: string }): string {
  const doc = documentoCliente(cliente)
  if (!doc) return cliente.nombreCompleto
  const prefijo = cliente.tipoDocumento?.trim() ? `${cliente.tipoDocumento.trim()} ` : ''
  return `${cliente.nombreCompleto} · ${prefijo}${doc}`
}

/** Normaliza texto para búsqueda: minúsculas y sin tildes/diacríticos. */
export function normalizarBusqueda(texto: string | null | undefined): string {
  if (!texto) return ''
  return texto
    .trim()
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .toLowerCase()
}

function soloAlfanumerico(texto: string | null | undefined): string {
  if (!texto) return ''
  return texto.replace(/[^a-zA-Z0-9]/g, '').toLowerCase()
}

/**
 * Coincidencia parcial e insensible a mayúsculas/tildes por DNI/RUC (completo o parcial),
 * nombre completo, razón social y teléfono. Cada palabra escrita debe coincidir en algún campo.
 */
export function coincideBusquedaCliente(
  cliente: Partial<ClienteIdentificable> & { nombreCompleto: string },
  consulta: string,
): boolean {
  const tokens = normalizarBusqueda(consulta).split(/\s+/).filter(Boolean)
  if (tokens.length === 0) return true

  const campos = [
    cliente.numeroDocumento,
    cliente.documentoIdentidad,
    cliente.nombreCompleto,
    cliente.razonSocial,
    cliente.telefono,
  ]
    .filter((valor): valor is string => Boolean(valor?.trim()))
    .map(normalizarBusqueda)

  const docCompacto = soloAlfanumerico(documentoCliente(cliente))

  return tokens.every((token) => {
    const tokenCompacto = soloAlfanumerico(token)
    const coincideTexto = campos.some((campo) => campo.includes(token))
    const coincideDoc = tokenCompacto.length > 0 && docCompacto.includes(tokenCompacto)
    return coincideTexto || coincideDoc
  })
}
