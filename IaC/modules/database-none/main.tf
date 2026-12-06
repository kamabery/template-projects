# No SQL database (dbProvider none) - the Widgets live in an Azure Table, exactly as they live in Azurite's under the
# AppHost. TableWidgetRepository reads and writes the table as the app identity, so the account takes no shared key
# and nothing here is a credential.
#
# Nothing creates the table at startup outside Development, so it is made here. It scales out: a table has no single
# writer, and there is nothing to mount.

resource "azurerm_storage_account" "main" {
  name                = substr("st${var.short_name}${var.environment}${var.suffix}", 0, 24)
  resource_group_name = var.resource_group_name
  location            = var.location

  account_tier             = "Standard"
  account_replication_type = "LRS"
  min_tls_version          = "TLS1_2"

  shared_access_key_enabled = false

  tags = var.tags
}

# Through the management plane (storage_account_id), so neither this configuration nor HCP needs a data-plane role.
resource "azurerm_storage_table" "widgets" {
  name               = "widgets"
  storage_account_id = azurerm_storage_account.main.id
}

# The API writes Widgets. Scoped to the one table, as flags.tf scopes the flag reader.
resource "azurerm_role_assignment" "table_data" {
  scope                = "${azurerm_storage_account.main.id}/tableServices/default/tables/${azurerm_storage_table.widgets.name}"
  role_definition_name = "Storage Table Data Contributor"
  principal_id         = var.secret_reader_principal_id
}

# Written to Key Vault like the server providers' connection strings, though it holds no credential, so that the API's
# hosting has one shape to handle: ConnectionStrings:appdb is the table endpoint, signed in to with the identity.
resource "azurerm_key_vault_secret" "appdb" {
  name         = "${var.shared_prefix}appdb-connection"
  key_vault_id = var.key_vault_id
  value        = azurerm_storage_account.main.primary_table_endpoint
}

# On the platform the vault is shared, so the app is granted its own secret and nothing else.
resource "azurerm_role_assignment" "appdb_secret" {
  count = var.shared_prefix == "" ? 0 : 1

  scope                = azurerm_key_vault_secret.appdb.resource_versionless_id
  role_definition_name = "Key Vault Secrets User"
  principal_id         = var.secret_reader_principal_id
}
