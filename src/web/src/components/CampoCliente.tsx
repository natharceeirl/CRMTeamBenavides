import { useMemo, useState } from 'react'
import { Button, Form, Select } from 'antd'
import { useClientes } from '../api/clientes'
import type { ClienteResponse } from '../api/tipos'
import { useSesion } from '../auth/sesion'
import { PERMISOS } from '../auth/acceso'
import { coincideBusquedaCliente, etiquetaCliente } from '../utils/clientes'
import { ModalCliente } from './ModalCliente'

type Props = {
  etiqueta?: string
  mensaje?: string
  placeholder?: string
  disabled?: boolean
  /** Cliente ya asociado (por ejemplo al editar una cita), para asegurar su etiqueta visible incluso antes de cargar la lista. */
  clienteInicial?: { id: string; nombreCompleto: string; numeroDocumento?: string | null; documentoIdentidad?: string | null; tipoDocumento?: string | null }
  /** Con el cliente nuevo ya elegido: la cita, por ejemplo, limpia la unidad. */
  alRegistrar?: (cliente: ClienteResponse) => void
}

type OpcionCliente = {
  value: string
  label: string
  cliente: Partial<ClienteResponse> & { id: string; nombreCompleto: string }
}

/**
 * El campo «clienteId» de un formulario. Permite buscar por DNI/documento o nombre
 * (coincidencia parcial en servidor y cliente) y muestra nombre + documento para
 * distinguir clientes homónimos. Quien tiene clientes.crear ve «Registrar cliente
 * nuevo»: el cliente se registra ahí mismo, sin salir del formulario, y queda elegido.
 */
export function CampoCliente({
  etiqueta = 'Cliente',
  mensaje = 'Elige el cliente',
  placeholder = 'Buscar por nombre o DNI',
  disabled = false,
  clienteInicial,
  alRegistrar,
}: Readonly<Props>) {
  const formulario = Form.useFormInstance()
  const [busqueda, setBusqueda] = useState('')
  const termino = busqueda.trim()
  const clientes = useClientes()
  const clientesBuscados = useClientes(termino.length > 0, termino)
  const { tienePermiso } = useSesion()
  const puedeRegistrar = tienePermiso(PERMISOS.clientesCrear) && !disabled
  const [registrando, setRegistrando] = useState(false)

  const opciones = useMemo<OpcionCliente[]>(() => {
    const porId = new Map<string, Partial<ClienteResponse> & { id: string; nombreCompleto: string }>()
    if (clienteInicial) {
      porId.set(clienteInicial.id, clienteInicial)
    }
    for (const cliente of clientes.data ?? []) {
      porId.set(cliente.id, cliente)
    }
    for (const cliente of clientesBuscados.data ?? []) {
      porId.set(cliente.id, cliente)
    }
    return [...porId.values()].map((cliente) => ({
      value: cliente.id,
      label: etiquetaCliente(cliente),
      cliente,
    }))
  }, [clienteInicial, clientes.data, clientesBuscados.data])

  return (
    <>
      <Form.Item
        label={etiqueta}
        name="clienteId"
        rules={[{ required: true, message: mensaje }]}
        extra={
          puedeRegistrar && (
            <Button type="link" size="small" style={{ paddingInline: 0 }} onClick={() => setRegistrando(true)}>
              Registrar cliente nuevo
            </Button>
          )
        }
      >
        <Select<string, OpcionCliente>
          disabled={disabled}
          showSearch={{
            onSearch: setBusqueda,
            filterOption: (entrada, opcion) =>
              opcion?.cliente ? coincideBusquedaCliente(opcion.cliente, entrada) : false,
          }}
          loading={clientes.isPending || (termino.length > 0 && clientesBuscados.isFetching)}
          placeholder={placeholder}
          notFoundContent="No se encontraron clientes"
          options={opciones}
          onChange={() => setBusqueda('')}
        />
      </Form.Item>
      <ModalCliente
        abierto={registrando}
        onCerrar={() => setRegistrando(false)}
        onGuardado={(cliente) => {
          setBusqueda('')
          formulario.setFieldValue('clienteId', cliente.id)
          alRegistrar?.(cliente)
        }}
      />
    </>
  )
}
