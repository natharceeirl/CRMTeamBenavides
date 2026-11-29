output "ip_estatica" {
  description = "IP pública fija de la instancia. Apuntar aquí el registro A «sistema» del dominio."
  value       = aws_lightsail_static_ip.crm.ip_address
}

output "nombre_instancia" {
  description = "Nombre de la instancia de Lightsail."
  value       = aws_lightsail_instance.crm.name
}

output "zona_disponibilidad" {
  description = "Zona de disponibilidad donde quedó la instancia."
  value       = aws_lightsail_instance.crm.availability_zone
}

output "huella_ssh_siguiente_paso" {
  description = "Recordatorio: tras el apply, sacar la huella con ssh-keyscan -t ed25519 <ip> y cargar los secretos de GitHub (ver docs/despliegue.md)."
  value       = "ssh-keyscan -t ed25519 ${aws_lightsail_static_ip.crm.ip_address}"
}
