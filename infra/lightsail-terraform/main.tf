# Infraestructura de la plataforma: SOLO AWS Lightsail en us-east-2 (Ohio), la única región
# en la que la SCP de la cuenta deja crear recursos (ver README.md, «Región»).
#
# Prohibido en este módulo (se cobran aparte y nos costaron de más en la cuenta
# provisional): VPC propias, NAT Gateways, EC2, ECS/Fargate, ECR, RDS y balanceadores.
# Si alguna vez hace falta algo de eso, se discute antes y va en otro módulo.

# La instancia. En el primer arranque corre preparar-servidor.sh (swap, Docker y clon
# de `main`). La ruta usa path.module para no depender del directorio desde donde se
# ejecute Terraform.
resource "aws_lightsail_instance" "crm" {
  name              = var.nombre_instancia
  availability_zone = var.zona_disponibilidad
  blueprint_id      = var.blueprint_id
  bundle_id         = var.bundle_id
  user_data         = file("${path.module}/../../despliegue/preparar-servidor.sh")

  # Snapshot automático diario de todo el disco (base, fotos y llaves de Data Protection).
  # Lightsail guarda los últimos 7. La hora va en UTC y en horas exactas: 09:00 UTC son las
  # 04:00 de Perú, una hora después de la copia diaria de la base (HORA_RESPALDO=03:00).
  # No reemplaza la copia externa semanal: los snapshots se pierden con la cuenta de AWS.
  add_on {
    type          = "AutoSnapshot"
    snapshot_time = "09:00"
    status        = "Enabled"
  }

  tags = {
    Proyecto = "crm-team-benavides"
    Gestion  = "terraform"
  }
}

# IP pública fija. Hay que apuntar aquí el registro A `sistema` del dominio.
resource "aws_lightsail_static_ip" "crm" {
  name = "${var.nombre_instancia}-ip"
}

resource "aws_lightsail_static_ip_attachment" "crm" {
  static_ip_name = aws_lightsail_static_ip.crm.name
  instance_name  = aws_lightsail_instance.crm.name
}

# Firewall de la instancia. Este recurso REEMPLAZA las reglas por defecto de Lightsail:
# deja abiertos únicamente TCP 22 (SSH), 80 (HTTP, para el certificado) y 443 (HTTPS).
# Todo lo demás queda cerrado.
#
# Los orígenes (cidrs, ipv6_cidrs) se declaran aunque sean los de por defecto: AWS los
# devuelve al leer las reglas y, si faltan aquí, cada plan propone recrear el firewall.
# El 22 queda abierto a todo internet porque los runners de GitHub Actions cambian de IP.
resource "aws_lightsail_instance_public_ports" "crm" {
  instance_name = aws_lightsail_instance.crm.name

  port_info {
    protocol   = "tcp"
    from_port  = 22
    to_port    = 22
    cidrs      = ["0.0.0.0/0"]
    ipv6_cidrs = ["::/0"]
  }

  port_info {
    protocol   = "tcp"
    from_port  = 80
    to_port    = 80
    cidrs      = ["0.0.0.0/0"]
    ipv6_cidrs = ["::/0"]
  }

  port_info {
    protocol   = "tcp"
    from_port  = 443
    to_port    = 443
    cidrs      = ["0.0.0.0/0"]
    ipv6_cidrs = ["::/0"]
  }
}
