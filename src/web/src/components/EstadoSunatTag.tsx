import { Tag } from 'antd'
import { colores } from '../theme/tokens'

const nombresEstado: Record<string, string> = {
  NoEnviado: 'No enviado',
  Firmado: 'Firmado',
  EnColaEnvio: 'En cola de envío',
  TicketPendiente: 'Ticket pendiente',
  Aceptado: 'Aceptado',
  AceptadoConObservaciones: 'Aceptado con observaciones',
  Rechazado: 'Rechazado',
  BajaSolicitada: 'Baja solicitada',
  DadoDeBaja: 'Dado de baja',
}

export function EstadoSunatTag({ estado }: Readonly<{ estado: string }>) {
  const aceptado = estado === 'Aceptado' || estado === 'AceptadoConObservaciones'
  const rechazado = estado === 'Rechazado'
  const fondo = aceptado ? colores.positivo600 : rechazado ? colores.acento600 : colores.neutro100

  return (
    <Tag style={{
      background: fondo,
      color: aceptado || rechazado ? colores.blanco : colores.neutro800,
      borderColor: aceptado || rechazado ? fondo : colores.neutro300,
      marginInlineEnd: 0,
      fontWeight: 600,
    }}>
      {nombresEstado[estado] ?? estado}
    </Tag>
  )
}
