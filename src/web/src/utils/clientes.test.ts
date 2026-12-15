import { describe, expect, it } from 'vitest'
import { coincideBusquedaCliente, documentoCliente, etiquetaCliente } from './clientes'

const jose = {
  nombreCompleto: 'José María Pérez López',
  tipoDocumento: 'DNI',
  numeroDocumento: '74829103',
  documentoIdentidad: '74829103',
  telefono: '987654321',
}

const homonimo = {
  nombreCompleto: 'Jose Maria Perez Quispe',
  tipoDocumento: 'DNI',
  numeroDocumento: '41205589',
  documentoIdentidad: '41205589',
  telefono: '912345678',
}

const sinDocumento = {
  nombreCompleto: 'Rosa Mamani',
  numeroDocumento: null,
  documentoIdentidad: null,
}

describe('utilidades de búsqueda de clientes (Agenda)', () => {
  it('formatea etiquetas identificables con documento cuando existe y solo nombre si no hay documento', () => {
    expect(documentoCliente(jose)).toBe('74829103')
    expect(etiquetaCliente(jose)).toBe('José María Pérez López · DNI 74829103')
    expect(etiquetaCliente(homonimo)).toBe('Jose Maria Perez Quispe · DNI 41205589')
    expect(etiquetaCliente(sinDocumento)).toBe('Rosa Mamani')
  })

  it('permite buscar por DNI completo, DNI parcial, nombre completo y nombre parcial sin tildes', () => {
    expect(coincideBusquedaCliente(jose, '74829103')).toBe(true)
    expect(coincideBusquedaCliente(jose, '7482')).toBe(true)
    expect(coincideBusquedaCliente(homonimo, '7482')).toBe(false)

    expect(coincideBusquedaCliente(jose, 'jose maria perez lopez')).toBe(true)
    expect(coincideBusquedaCliente(jose, 'perez')).toBe(true)
    expect(coincideBusquedaCliente(homonimo, 'perez')).toBe(true)
    expect(coincideBusquedaCliente(jose, 'perez 7482')).toBe(true)
    expect(coincideBusquedaCliente(homonimo, 'perez 7482')).toBe(false)
  })
})
