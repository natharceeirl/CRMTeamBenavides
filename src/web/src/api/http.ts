import type { ActivarCuentaRequest, RespuestaLogin, SolicitudLogin } from './tipos'

// Todas las llamadas salen contra el mismo origen; el proxy de Vite las manda
// al backend (ver vite.config.ts).
const RUTA_BASE = '/api'
const CLAVE_SESION = 'tb.sesion'

/** Lo que devuelve el login: los dos tokens y sus vencimientos. */
export type Sesion = RespuestaLogin

export class ErrorApi extends Error {
  readonly estado: number
  /** El JSON que vino con el error, si vino: el importador manda ahí los errores por fila. */
  readonly cuerpo: unknown

  constructor(estado: number, mensaje: string, cuerpo: unknown = null) {
    super(mensaje)
    this.name = 'ErrorApi'
    this.estado = estado
    this.cuerpo = cuerpo
  }
}

type Opciones = {
  metodo?: 'GET' | 'POST' | 'PUT' | 'PATCH' | 'DELETE'
  cuerpo?: unknown
}

let sesion: Sesion | null = recuperarSesion()
let renovacionEnCurso: Promise<Sesion | null> | null = null
const oyentes = new Set<(sesion: Sesion | null) => void>()

function recuperarSesion(): Sesion | null {
  try {
    const guardada = localStorage.getItem(CLAVE_SESION)
    return guardada ? (JSON.parse(guardada) as Sesion) : null
  } catch {
    // Navegación privada o almacenamiento bloqueado: la sesión vive en memoria.
    return null
  }
}

export function sesionActual(): Sesion | null {
  return sesion
}

export function guardarSesion(nueva: Sesion | null): void {
  sesion = nueva

  try {
    if (nueva) {
      localStorage.setItem(CLAVE_SESION, JSON.stringify(nueva))
    } else {
      localStorage.removeItem(CLAVE_SESION)
    }
  } catch {
    // Sin almacenamiento la sesión se pierde al recargar, pero la app funciona.
  }

  for (const oyente of oyentes) {
    oyente(nueva)
  }
}

/** Avisa cuando la sesión cambia: al entrar, al salir o cuando el refresh falla. */
export function escucharSesion(oyente: (sesion: Sesion | null) => void): () => void {
  oyentes.add(oyente)
  return () => {
    oyentes.delete(oyente)
  }
}

function venció(fecha: string): boolean {
  const vencimiento = Date.parse(fecha)
  if (Number.isNaN(vencimiento)) {
    return false
  }
  // Medio minuto de margen para no mandar un token que vence en el camino.
  return vencimiento - 30_000 <= Date.now()
}

async function interpretar<T>(respuesta: Response): Promise<T> {
  // Primero el error: un 404 o un 403 sin cuerpo (Results.NotFound(), Results.Forbid())
  // también llega con content-length 0 y no es un éxito sin datos.
  const vacia = respuesta.status === 204 || respuesta.headers.get('content-length') === '0'
  const texto = vacia ? '' : await respuesta.text()

  if (!respuesta.ok) {
    const datos = leerJson(texto)
    throw new ErrorApi(respuesta.status, mensajeDeError(respuesta.status, datos), datos)
  }

  return (vacia ? undefined : texto ? JSON.parse(texto) : null) as T
}

/** El cuerpo de un error puede no ser JSON (la página de un proxy, por ejemplo). */
function leerJson(texto: string): unknown {
  if (!texto) return null
  try {
    return JSON.parse(texto)
  } catch {
    return null
  }
}

/** El motivo que manda la API, si lo manda. */
function detalleDelError(datos: unknown): string | null {
  // La mayoría de endpoints responde { error }; caja chica y configuración, { mensaje }.
  if (datos && typeof datos === 'object') {
    for (const clave of ['error', 'mensaje'] as const) {
      const detalle = (datos as Record<string, unknown>)[clave]
      if (typeof detalle === 'string' && detalle.length > 0) {
        return detalle
      }
    }
  }
  return null
}

function mensajeDeError(estado: number, datos: unknown): string {
  const detalle = detalleDelError(datos)
  if (detalle) return detalle

  if (estado === 401) return 'La sesión expiró. Vuelve a iniciar sesión.'
  if (estado === 403) return 'No tienes permiso para esta operación.'
  if (estado === 404) return 'No se encontró el registro.'
  return 'No se pudo completar la operación.'
}

async function enviar(ruta: string, opciones: Opciones): Promise<Response> {
  const cabeceras: Record<string, string> = {}

  if (opciones.cuerpo !== undefined) {
    cabeceras['Content-Type'] = 'application/json'
  }
  if (sesion) {
    cabeceras.Authorization = `Bearer ${sesion.accessToken}`
  }

  return await fetch(`${RUTA_BASE}${ruta}`, {
    method: opciones.metodo ?? 'GET',
    headers: cabeceras,
    body: opciones.cuerpo === undefined ? undefined : JSON.stringify(opciones.cuerpo),
  })
}

/**
 * Llama a la API con el token puesto. Si el access token venció, lo renueva
 * antes de salir; si el backend igual responde 401, lo intenta una sola vez más
 * y, si tampoco, cierra la sesión para que la app mande al login.
 */
export async function solicitar<T>(ruta: string, opciones: Opciones = {}): Promise<T> {
  if (sesion && venció(sesion.accessTokenExpiration)) {
    await renovarSesion()
  }

  const respuesta = await enviar(ruta, opciones)

  if (respuesta.status !== 401 || !sesion) {
    return await interpretar<T>(respuesta)
  }

  const renovada = await renovarSesion()
  if (!renovada) {
    guardarSesion(null)
    throw new ErrorApi(401, 'La sesión expiró. Vuelve a iniciar sesión.')
  }

  return await interpretar<T>(await enviar(ruta, opciones))
}

/**
 * Descarga un archivo protegido (una foto de la orden) con el token puesto.
 * Una etiqueta <img> apuntando a la API no manda el encabezado Authorization.
 */
export async function solicitarBlob(ruta: string): Promise<Blob> {
  if (sesion && venció(sesion.accessTokenExpiration)) {
    await renovarSesion()
  }

  let respuesta = await enviar(ruta, {})
  if (respuesta.status === 401 && sesion) {
    const renovada = await renovarSesion()
    if (!renovada) {
      guardarSesion(null)
      throw new ErrorApi(401, 'La sesión expiró. Vuelve a iniciar sesión.')
    }
    respuesta = await enviar(ruta, {})
  }

  if (!respuesta.ok) {
    throw new ErrorApi(respuesta.status, mensajeDeError(respuesta.status, null))
  }
  return await respuesta.blob()
}

export async function solicitarFormData<T>(
  ruta: string,
  formData: FormData,
  metodo: 'POST' | 'PUT' = 'POST',
): Promise<T> {
  if (sesion && venció(sesion.accessTokenExpiration)) {
    await renovarSesion()
  }

  const cabeceras: Record<string, string> = {}
  if (sesion) {
    cabeceras.Authorization = `Bearer ${sesion.accessToken}`
  }

  const enviarForm = () =>
    fetch(`${RUTA_BASE}${ruta}`, {
      method: metodo,
      headers: cabeceras,
      body: formData,
    })

  let respuesta = await enviarForm()

  if (respuesta.status === 401 && sesion) {
    const renovada = await renovarSesion()
    if (!renovada) {
      guardarSesion(null)
      throw new ErrorApi(401, 'La sesión expiró. Vuelve a iniciar sesión.')
    }
    if (sesion) {
      cabeceras.Authorization = `Bearer ${sesion.accessToken}`
    }
    respuesta = await enviarForm()
  }

  return await interpretar<T>(respuesta)
}

/**
 * Renueva los tokens. Varias llamadas en paralelo comparten una sola renovación,
 * porque el backend rota el refresh token: el segundo intento fallaría.
 */
export function renovarSesion(): Promise<Sesion | null> {
  const refreshToken = sesion?.refreshToken
  if (!refreshToken) {
    return Promise.resolve(null)
  }

  renovacionEnCurso ??= (async () => {
    try {
      const respuesta = await fetch(`${RUTA_BASE}/auth/refresh`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ refreshToken }),
      })

      if (!respuesta.ok) {
        return null
      }

      const renovada = (await respuesta.json()) as Sesion
      guardarSesion(renovada)
      return renovada
    } catch {
      return null
    } finally {
      renovacionEnCurso = null
    }
  })()

  return renovacionEnCurso
}

export async function iniciarSesion(datos: SolicitudLogin): Promise<Sesion> {
  let respuesta: Response

  try {
    respuesta = await fetch(`${RUTA_BASE}/auth/login`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(datos),
    })
  } catch {
    throw new ErrorApi(0, 'No se pudo conectar con el servidor. ¿Está levantada la API?')
  }

  // La API dice el motivo: credenciales, con el aviso del bloqueo, o demasiados intentos desde esta conexión.
  if (respuesta.status === 401 || respuesta.status === 429) {
    const detalle = detalleDelError(leerJson(await respuesta.text()))
    const respaldo =
      respuesta.status === 401
        ? 'Correo o contraseña incorrectos.'
        : 'Demasiados intentos de inicio de sesión. Espera un minuto y vuelve a intentar.'
    throw new ErrorApi(respuesta.status, detalle ?? respaldo)
  }
  if (!respuesta.ok) {
    throw new ErrorApi(respuesta.status, 'No se pudo iniciar sesión.')
  }

  const nueva = (await respuesta.json()) as Sesion
  guardarSesion(nueva)
  return nueva
}

/** Cierra la sesión en el servidor y limpia el almacenamiento local. */
/**
 * El cliente activa su cuenta del portal con su DNI y el código que le dieron en el
 * taller. La API la deja abierta: responde con la sesión, como el login.
 */
export async function activarCuenta(datos: ActivarCuentaRequest): Promise<Sesion> {
  let respuesta: Response

  try {
    respuesta = await fetch(`${RUTA_BASE}/auth/activar-cuenta`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(datos),
    })
  } catch {
    throw new ErrorApi(0, 'No se pudo conectar con el servidor. Revisa tu conexión y vuelve a intentar.')
  }

  if (!respuesta.ok) {
    const detalle = detalleDelError(leerJson(await respuesta.text()))
    const respaldo =
      respuesta.status === 429
        ? 'Demasiados intentos desde esta conexión. Espera un minuto y vuelve a intentar.'
        : 'No se pudo activar la cuenta.'
    throw new ErrorApi(respuesta.status, detalle ?? respaldo)
  }

  const nueva = (await respuesta.json()) as Sesion
  guardarSesion(nueva)
  return nueva
}

export async function terminarSesion(): Promise<void> {
  try {
    if (sesion) {
      await fetch(`${RUTA_BASE}/auth/logout`, {
        method: 'POST',
        headers: {
          Authorization: `Bearer ${sesion.accessToken}`,
        },
      })
    }
  } catch {
    // Si la llamada falla o no hay conexión, la sesión local se descarta de todas formas.
  } finally {
    guardarSesion(null)
  }
}
