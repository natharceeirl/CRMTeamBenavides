# infra/lightsail-terraform

Infraestructura como código de la plataforma, **acotada a AWS Lightsail en `us-east-1`**. Deja lista, versionada y revisable la instancia para que, apenas Team Benavides entregue la cuenta nueva de AWS, el aprovisionamiento sea `terraform apply` + apuntar el DNS + cargar secretos.

## Qué declara

| Recurso | Para qué |
|---|---|
| `aws_lightsail_instance` | La instancia `crm-team-benavides` (Ubuntu 24.04, plan 2 GB) con `preparar-servidor.sh` como script de arranque |
| `aws_lightsail_static_ip` + `_attachment` | IP pública fija, para el registro A `sistema` del dominio |
| `aws_lightsail_instance_public_ports` | Firewall: **solo** TCP 22, 80 y 443; cierra el resto |

**Fuera de este módulo a propósito:** VPC propias, NAT Gateways, EC2, ECS/Fargate, ECR, RDS y balanceadores. Se cobran aparte y en la cuenta provisional costaron más que el servidor.

## Antes del apply: confirmar los ids con la cuenta real

Los dos ids (`bundle_id`, `blueprint_id`) no tienen default: hay que confirmarlos con la CLI para no provisionar un plan equivocado.

```bash
aws lightsail get-bundles    --region us-east-1   # bundle_id del plan 2 GB (2 vCPU, 60 GB SSD)
aws lightsail get-blueprints --region us-east-1   # blueprint_id de Ubuntu 24.04 LTS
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
terraform plan        # requiere credenciales de AWS: se corre el día que tengamos la cuenta
terraform apply       # idem; crea los recursos reales
```

- `init`, `fmt` y `validate` corren **ahora**, sin credenciales ni recursos reales.
- `plan` y `apply` esperan a tener las credenciales de la cuenta de Team Benavides.
- Las credenciales van en el entorno (`AWS_ACCESS_KEY_ID` / `AWS_SECRET_ACCESS_KEY`) o en un perfil de `aws configure`. **Nunca** en el repositorio ni en `.tf`.

## Después del apply

1. `terraform output ip_estatica` → crear el registro A `sistema` apuntando a esa IP.
2. Sacar la huella SSH y cargar los secretos de GitHub Actions (`SERVIDOR_HOST`, `SERVIDOR_SSH_HUELLA`, `SERVIDOR_SSH_CLAVE`) — ver [docs/despliegue.md](../../docs/despliegue.md).
3. Seguir «Primera vez en un servidor» del mismo documento.

## Estado y secretos

`terraform.tfstate` puede contener datos sensibles y queda fuera del repositorio (`.gitignore`). Para trabajo en equipo conviene un backend remoto (S3 + DynamoDB) a nombre de Team Benavides; se decide al tener la cuenta.
