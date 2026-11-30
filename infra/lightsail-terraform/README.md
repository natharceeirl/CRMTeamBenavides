# infra/lightsail-terraform

Infraestructura como código de la plataforma, **acotada a AWS Lightsail en `us-east-2` (Ohio)**. Se aplicó el 30/11/2026 en la cuenta de Team Benavides: creó la instancia, su IP fija y su firewall.

## Qué declara

| Recurso | Para qué |
|---|---|
| `aws_lightsail_instance` | La instancia `crm-team-benavides` (Ubuntu 24.04, plan 2 GB) con `preparar-servidor.sh` como script de arranque y un snapshot automático diario a las 09:00 UTC (se guardan los últimos 7) |
| `aws_lightsail_static_ip` + `_attachment` | IP pública fija, para el registro A `sistema` del dominio |
| `aws_lightsail_instance_public_ports` | Firewall: **solo** TCP 22, 80 y 443; cierra el resto |

**Fuera de este módulo a propósito:** VPC propias, NAT Gateways, EC2, ECS/Fargate, ECR, RDS y balanceadores. Se cobran aparte y en la cuenta provisional costaron más que el servidor.

## Región

La cuenta de Team Benavides se creó con el registro nuevo de AWS, y su SCP solo deja crear recursos en us-east-2. En us-east-1, Lightsail solo permite consultas y el `apply` falla con «explicit deny in a service control policy». Detalle en [docs/despliegue.md](../../docs/despliegue.md), sección «Servidor».

## Antes del apply: confirmar los ids con la cuenta real

Los dos ids (`bundle_id`, `blueprint_id`) no tienen default: hay que confirmarlos con la CLI para no provisionar un plan equivocado.

```bash
aws lightsail get-bundles    --region us-east-2   # bundle_id del plan 2 GB (2 vCPU, 60 GB SSD)
aws lightsail get-blueprints --region us-east-2   # blueprint_id de Ubuntu 24.04 LTS
```

Con esos valores:

```bash
cp terraform.tfvars.example terraform.tfvars   # y completar bundle_id / blueprint_id
```

## Flujo de Terraform

```bash
terraform init       # descarga el provider (no necesita credenciales de AWS)
terraform fmt        # formato
terraform validate   # sintaxis y tipos (offline, tras init)
terraform plan        # requiere credenciales de AWS
terraform apply       # idem; crea los recursos reales
```

- `init`, `fmt` y `validate` corren sin credenciales ni recursos reales.
- `plan` y `apply` necesitan las credenciales del usuario IAM de NATHARCE, nunca las del usuario raíz.
- Conviene guardar el plan revisado y aplicar exactamente ese: `terraform plan -out=crm.tfplan` y después `terraform apply crm.tfplan`. En Windows PowerShell 5.1 el argumento va entre comillas (`'-out=crm.tfplan'`), porque si no PowerShell lo parte en el punto.
- Las credenciales van en el entorno (`AWS_ACCESS_KEY_ID` / `AWS_SECRET_ACCESS_KEY`) o en un perfil de `aws configure`. **Nunca** en el repositorio ni en `.tf`.

## Después del apply

1. `terraform output ip_estatica` → crear el registro A `sistema` apuntando a esa IP.
2. Sacar la huella SSH y cargar los secretos de GitHub Actions (`SERVIDOR_HOST`, `SERVIDOR_SSH_HUELLA`, `SERVIDOR_SSH_CLAVE`) — ver [docs/despliegue.md](../../docs/despliegue.md).
3. Seguir «Primera vez en un servidor» del mismo documento.

## Estado y secretos

`terraform.tfstate` puede contener datos sensibles y queda fuera del repositorio (`.gitignore`). El estado del servidor actual está solo en la PC desde la que se hizo el `apply`: hay que guardar una copia fuera del repositorio. Sin él, Terraform ya no reconoce la instancia como suya y habría que importarla. Para trabajo en equipo convendría un backend remoto a nombre de Team Benavides; S3 queda fuera mientras la cuenta use solo Lightsail.
