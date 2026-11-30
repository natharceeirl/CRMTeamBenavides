variable "region" {
  description = "Región de AWS. La plataforma vive solo en Lightsail, en us-east-2: la SCP de la cuenta no deja crear recursos en otra."
  type        = string
  default     = "us-east-2"
}

variable "zona_disponibilidad" {
  description = "Zona de disponibilidad dentro de la región (ej: us-east-2a)."
  type        = string
  default     = "us-east-2a"
}

variable "nombre_instancia" {
  description = "Nombre de la instancia de Lightsail."
  type        = string
  default     = "crm-team-benavides"
}

# Sin default a propósito: obliga a confirmar el id real con la CLI antes del apply,
# para no provisionar por error un plan más caro que el de 2 GB.
variable "bundle_id" {
  description = "Plan de Lightsail: 2 GB RAM / 2 vCPU / 60 GB SSD. Confirmar con: aws lightsail get-bundles --region us-east-2"
  type        = string
}

# Sin default a propósito: confirmar con la CLI que corresponde a Ubuntu 24.04 LTS.
variable "blueprint_id" {
  description = "Imagen base Ubuntu 24.04 LTS. Confirmar con: aws lightsail get-blueprints --region us-east-2"
  type        = string
}
