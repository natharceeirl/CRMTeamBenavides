terraform {
  required_version = ">= 1.6.0"

  required_providers {
    aws = {
      source  = "hashicorp/aws"
      version = "~> 5.70"
    }
  }
}

# Las credenciales NO van aquí: se toman del entorno (AWS_ACCESS_KEY_ID /
# AWS_SECRET_ACCESS_KEY) o de un perfil con `aws configure`. Nunca en el repositorio.
provider "aws" {
  region = var.region
}
