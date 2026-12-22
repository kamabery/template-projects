# Provider and Terraform version pins.
#
# Pinned rather than floating for the same reason Directory.Packages.props pins every NuGet
# package: a scaffold has to plan the same way on a clean machine six months from now.

terraform {
  required_version = ">= 1.9.0"

  required_providers {
    azurerm = {
      source  = "hashicorp/azurerm"
      version = "~> 4.14"
    }

    # Used only by the Static Web App linked-backend registration, which the azurerm provider does
    # not model. See frontend.react.tf.
    azapi = {
      source  = "Azure/azapi"
      version = "~> 2.12"
    }

    random = {
      source  = "hashicorp/random"
      version = "~> 3.6"
    }

    # Used only by the auth add-on (auth.entra-external.tf). Declared here because a module may
    # have only one required_providers block; without that add-on they are downloaded and never
    # configured.
    azuread = {
      source  = "hashicorp/azuread"
      version = "~> 3.10"
    }

    msgraph = {
      source  = "microsoft/msgraph"
      version = "~> 0.6"
    }

    # Used only by the storage module under database-none and the events add-on. Declared here so the
    # one committed .terraform.lock.hcl is right for every scaffold: without it, `terraform init` in a
    # scaffold that has neither removes the entry, and leaves the checkout dirty.
    time = {
      source  = "hashicorp/time"
      version = "~> 0.13"
    }
  }
}
