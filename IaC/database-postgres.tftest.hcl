# Offline: every provider is mocked.
#
#   terraform init -backend=false
#   terraform test -var-file=envs/ephemeral.tfvars
#
# dbProvider postgres: the connection strings the app deploys with. Ships only in a postgres scaffold, with its module.
#
# The run applies rather than plans, because the password in both strings is unknown until then. Nothing real is made.

mock_provider "azurerm" {
  # Other resources parse the server's id, so the mock's random string will not do.
  mock_resource "azurerm_postgresql_flexible_server" {
    defaults = {
      id   = "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/rg-shelf-j012/providers/Microsoft.DBforPostgreSQL/flexibleServers/psql-shelf-j012-abcde"
      fqdn = "psql-shelf-j012-abcde.postgres.database.azure.com"
    }
  }
}

variables {
  resource_group_name            = "rg-shelf-j012"
  location                       = "westus2"
  name_prefix                    = "shelf"
  short_name                     = "shelf"
  environment                    = "j012"
  suffix                         = "abcde"
  key_vault_id                   = "/subscriptions/00000000-0000-0000-0000-000000000000/resourceGroups/rg-shelf-j012/providers/Microsoft.KeyVault/vaults/kv-shelf-j012-abcde"
  container_app_environment_id   = null
  container_app_environment_name = null
  include_events                 = true
  secret_reader_principal_id     = "33333333-3333-3333-3333-333333333333"
  platform                       = null
  tags                           = {}
}

run "connections_verify_the_server" {
  command = apply

  module {
    source = "./modules/database-postgres"
  }

  assert {
    condition = nonsensitive(
      strcontains(azurerm_key_vault_secret.appdb.value, "SSL Mode=VerifyFull") &&
      !strcontains(azurerm_key_vault_secret.appdb.value, "Trust Server Certificate")
    )
    error_message = "The API's connection must check the server's certificate and host name (SSL Mode=VerifyFull), and never trust any certificate."
  }

  assert {
    condition = nonsensitive(
      strcontains(azurerm_key_vault_secret.eventstore[0].value, "SSL Mode=VerifyFull") &&
      !strcontains(azurerm_key_vault_secret.eventstore[0].value, "Trust Server Certificate")
    )
    error_message = "The event store's connection must check the server's certificate and host name (SSL Mode=VerifyFull), and never trust any certificate."
  }
}
