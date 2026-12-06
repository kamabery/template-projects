# Offline: every provider is mocked.
#
#   terraform init -backend=false
#   terraform test -var-file=envs/ephemeral.tfvars
#
# dbProvider none (spec appservice-free-hosting): no SQL database. The Widgets live in an Azure Table, read and written
# by the app identity, so the account allows no shared keys. Ships only in a none scaffold, with its module.

mock_provider "azurerm" {}

override_resource {
  target          = azurerm_storage_account.main
  override_during = plan
  values = {
    id                     = "/subscriptions/s/resourceGroups/rg-shelf-j012/providers/Microsoft.Storage/storageAccounts/stshelfj012abcde"
    primary_table_endpoint = "https://stshelfj012abcde.table.core.windows.net/"
  }
}

variables {
  resource_group_name            = "rg-shelf-j012"
  location                       = "westus2"
  name_prefix                    = "shelf"
  short_name                     = "shelf"
  environment                    = "j012"
  suffix                         = "abcde"
  key_vault_id                   = "/subscriptions/s/resourceGroups/rg-shelf-j012/providers/Microsoft.KeyVault/vaults/kv-shelf-j012-abcde"
  container_app_environment_id   = null
  container_app_environment_name = null
  include_events                 = false
  secret_reader_principal_id     = "33333333-3333-3333-3333-333333333333"
  tags                           = {}
}

run "the_widgets_are_a_table_in_an_account_with_no_shared_keys" {
  command = plan

  module {
    source = "./modules/database-none"
  }

  assert {
    condition     = azurerm_storage_account.main.shared_access_key_enabled == false && azurerm_storage_account.main.min_tls_version == "TLS1_2"
    error_message = "The app signs in with its identity, so the account takes no shared key."
  }

  assert {
    condition     = azurerm_storage_table.widgets.name == "widgets" && azurerm_storage_table.widgets.storage_account_id == azurerm_storage_account.main.id
    error_message = "The IaC makes the table TableWidgetRepository reads (TableName = \"widgets\"); nothing in Azure creates it at startup."
  }
}

run "the_app_identity_reads_and_writes_the_table" {
  command = plan

  module {
    source = "./modules/database-none"
  }

  assert {
    condition     = azurerm_role_assignment.table_data.role_definition_name == "Storage Table Data Contributor" && azurerm_role_assignment.table_data.principal_id == "33333333-3333-3333-3333-333333333333"
    error_message = "The API writes Widgets, so the app identity is a Table Data Contributor."
  }

  assert {
    condition     = azurerm_role_assignment.table_data.scope == "${azurerm_storage_account.main.id}/tableServices/default/tables/widgets"
    error_message = "Scoped to the one table, as flags.tf scopes its reader."
  }
}

run "the_connection_string_is_the_table_endpoint" {
  command = plan

  module {
    source = "./modules/database-none"
  }

  assert {
    condition     = azurerm_key_vault_secret.appdb.value == "https://stshelfj012abcde.table.core.windows.net/"
    error_message = "ConnectionStrings:appdb holds the account's table endpoint; PersistenceConfigurator signs in to it with DefaultAzureCredential."
  }

  assert {
    condition     = output.provider_name == "none" && output.single_writer == false && length(output.volumes) == 0
    error_message = "Database:Provider is none, a table scales out, and there is nothing to mount."
  }
}

run "on_the_platform_the_app_is_granted_only_its_own_secret" {
  command = plan

  module {
    source = "./modules/database-none"
  }

  variables {
    shared_prefix = "shelf-j012-"
  }

  assert {
    condition     = azurerm_key_vault_secret.appdb.name == "shelf-j012-appdb-connection" && length(azurerm_role_assignment.appdb_secret) == 1
    error_message = "In the shared vault the secret carries the preview's prefix and the app reads only it."
  }
}
