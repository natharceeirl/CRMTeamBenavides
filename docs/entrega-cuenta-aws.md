# Checklist: día de entrega de la cuenta de AWS

Para ejecutar **el mismo día** que Team Benavides entregue la cuenta nueva de AWS (en plan de pago, a nombre de la empresa). El objetivo: dejarla segura, controlada en costos y lista para provisionar con el módulo de Terraform ([infra/lightsail-terraform/](../infra/lightsail-terraform/)). Marcar cada casilla al completarla.

> La plataforma usa **solo Lightsail**. Todo lo demás (EC2, ECS, ECR, VPC, NAT) se cobra aparte y en la cuenta provisional costó más que el servidor.

## 1. Titularidad y datos fiscales (antes del primer cobro)

Si falta el RUC y la dirección fiscal al momento del primer cobro, AWS aplica **18 % de IGV** automáticamente. Hacer esto **antes** de crear cualquier recurso.

- [ ] El correo raíz de la cuenta es un buzón **de la empresa** (no personal), con acceso para más de una persona.
- [ ] Hay una **tarjeta en dólares** de Team Benavides cargada como medio de pago.
- [ ] En **Billing → Tax settings** están registrados el **RUC** y la **dirección fiscal** de Team Benavides.
- [ ] La moneda y el país de la cuenta son los correctos.

## 2. Seguridad y gobernanza

- [ ] **MFA activado en el usuario raíz** (app de autenticación o llave física).
- [ ] El usuario raíz **no tiene ninguna Access Key** (si existe alguna, borrarla).
- [ ] Contraseña del raíz fuerte y **única**, guardada donde la empresa guarda sus credenciales.
- [ ] Creado un **usuario IAM para NATHARCE** con **MFA obligatorio**, para el trabajo diario.
- [ ] Ese usuario IAM tiene permisos **restringidos exclusivamente** a `lightsail:*` y a lectura de facturación. El raíz queda solo para pagos y administración de la cuenta.

Política IAM mínima para el usuario de NATHARCE:

```json
{
  "Version": "2012-10-17",
  "Statement": [
    {
      "Sid": "LightsailCompleto",
      "Effect": "Allow",
      "Action": "lightsail:*",
      "Resource": "*"
    },
    {
      "Sid": "LecturaFacturacion",
      "Effect": "Allow",
      "Action": [
        "ce:*",
        "budgets:ViewBudget",
        "aws-portal:ViewBilling"
      ],
      "Resource": "*"
    }
  ]
}
```

> Si se quiere que este usuario además **cree/edite** el presupuesto del paso 3, cambiar `budgets:ViewBudget` por `budgets:*`. Para solo lectura, dejar `ViewBudget`.

## 3. Control de costos

- [ ] **Presupuesto mensual de US$ 15** (Billing → Budgets).
- [ ] Alertas de ese presupuesto sobre el **gasto real** al **50 %, 80 % y 100 %**.
- [ ] Alerta adicional al **100 % del gasto pronosticado** (forecast).
- [ ] Las alertas llegan a un correo **que alguien lee todos los días**.
- [ ] **AWS Cost Anomaly Detection** activado, con un monitor **por servicio** y su alerta por correo.
- [ ] Verificado que **no quedó nada corriendo fuera de Lightsail** (Billing → Bills, y revisar EC2/ECS/ECR/VPC por si la cuenta trae algo preexistente).

## 4. Provisionar y publicar

- [ ] `aws configure` (o variables de entorno) con las credenciales del usuario IAM, región `us-east-1`.
- [ ] Confirmar los ids: `aws lightsail get-bundles --region us-east-1` y `aws lightsail get-blueprints --region us-east-1`; completar `terraform.tfvars`.
- [ ] `terraform init && terraform validate && terraform plan`, revisar y `terraform apply` ([infra/lightsail-terraform/README.md](../infra/lightsail-terraform/README.md)).
- [ ] Crear el registro A **`sistema`** apuntando a la IP estática (`terraform output ip_estatica`).
- [ ] Cargar los secretos de GitHub Actions (`SERVIDOR_HOST`, `SERVIDOR_SSH_HUELLA`, `SERVIDOR_SSH_CLAVE`) y seguir «Primera vez en un servidor» de [docs/despliegue.md](despliegue.md).

## 5. Cuenta provisional `706637772881`: abandonada

Se decidió **crear todo de cero**: no se rescata nada de la cuenta provisional, así que el servidor nuevo arranca con la base vacía (ver «Primera vez en un servidor» en [docs/despliegue.md](despliegue.md)). La cuenta se cerró el **25/11/2026** y AWS la borra sola a los ~90 días (**~23/02/2027**). **No reabrirla:** reabrirla vuelve a cobrar todo lo que quede dentro. Se deja vencer sin tocarla.

---

**Relacionado:** [docs/despliegue.md](despliegue.md) (servidor, mudanza, secretos de GitHub) e [infra/lightsail-terraform/](../infra/lightsail-terraform/) (aprovisionamiento).
