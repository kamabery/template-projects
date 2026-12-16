# Offline, every provider mocked. Ships with the events add-on only, because a test file that names a
# resource Terraform cannot find fails the whole run, in every scaffold without it.
#
#   terraform init -backend=false
#   terraform test -var-file=envs/ephemeral.tfvars

mock_provider "azurerm" {
  mock_data "azurerm_client_config" {
    defaults = {
      tenant_id = "00000000-0000-0000-0000-000000000000"
      object_id = "00000000-0000-0000-0000-000000000000"
    }
  }
}

mock_provider "azapi" {}

# Only the auth add-on uses these two; mocking a provider a scaffold never configures is harmless.
mock_provider "azuread" {
  mock_data "azuread_service_principal" {
    defaults = {
      object_id = "00000000-0000-0000-0000-000000000000"
      oauth2_permission_scope_ids = {
        openid         = "00000000-0000-0000-0000-000000000001"
        profile        = "00000000-0000-0000-0000-000000000002"
        offline_access = "00000000-0000-0000-0000-000000000003"
      }
    }
  }
}

mock_provider "msgraph" {}

variables {
  # The hosting these runs assume; a run that tests App Service F1 sets its own. Named here so a scaffold whose
  # envs say appservice-free (factory scaffold-hosting) still passes `terraform test -var-file=envs/<env>.tfvars`.
  hosting = "containerapps"

  project_name = "shelf"
  environment  = "j012"
  location     = "centralus"

  include_events = true

  # The auth add-on refuses to plan without its External tenant. A scaffold without auth does not
  # declare these.
  entra_external_tenant_id    = "00000000-0000-0000-0000-000000000000"
  entra_external_subdomain    = "shelfqa"
  entra_external_user_flow_id = "00000000-0000-0000-0000-000000000000"

  platform = {
    location                   = "centralus"
    environment_id             = "/subscriptions/s/resourceGroups/rg-factory-platform/providers/Microsoft.App/managedEnvironments/cae-factory-platform"
    environment_name           = "cae-factory-platform"
    environment_domain         = "calm.centralus.azurecontainerapps.io"
    log_analytics_workspace_id = "/subscriptions/s/resourceGroups/rg-factory-platform/providers/Microsoft.OperationalInsights/workspaces/log-factory-platform"
    key_vault_id               = "/subscriptions/s/resourceGroups/rg-factory-platform/providers/Microsoft.KeyVault/vaults/kv-factory-abc"
    key_vault_name             = "kv-factory-abc"
    postgres_server_id         = "/subscriptions/s/resourceGroups/rg-factory-platform/providers/Microsoft.DBforPostgreSQL/flexibleServers/psql-factory-abc"
    postgres_server_name       = "psql-factory-abc"
    postgres_server_fqdn       = "psql-factory-abc.postgres.database.azure.com"
    postgres_resource_group    = "rg-factory-platform"
  }
}

run "the_events_app_cannot_collide_on_the_platform" {
  command = plan

  assert {
    condition     = azurerm_container_app.events[0].name == "ca-shelf-j012-events"
    error_message = "Container app names are unique within an environment, so a preview's carry its id."
  }
}
# Every service that runs the application's code exports through servicedefaults, so every one needs the
# connection string - not only the API.
run "the_events_services_get_the_application_insights_connection_string" {
  command = plan

  # A known value, so the Function app's setting can be compared at plan time.
  override_resource {
    target          = azurerm_application_insights.main
    override_during = plan
    values = {
      connection_string = "InstrumentationKey=00000000-0000-0000-0000-000000000000"
    }
  }

  assert {
    condition     = contains([for env in azurerm_container_app.events[0].template[0].container[0].env : env.name], "APPLICATIONINSIGHTS_CONNECTION_STRING")
    error_message = "The events service exports to Application Insights only when APPLICATIONINSIGHTS_CONNECTION_STRING is set."
  }
  assert {
    condition     = azurerm_function_app_flex_consumption.consumer.site_config[0].application_insights_connection_string == azurerm_application_insights.main.connection_string
    error_message = "The Function app must report to the same Application Insights as the services it serves."
  }
}

run "the_events_app_probes_alive" {
  command = plan

  variables {
    image_tag = "abc123"
  }

  assert {
    condition     = azurerm_container_app.events[0].template[0].container[0].liveness_probe[0].path == "/alive" && azurerm_container_app.events[0].template[0].container[0].readiness_probe[0].path == "/alive"
    error_message = "The events app's probes must hit /alive: /health includes the database, and /openapi/v1.json is traced."
  }
}

# azurerm's own storage account cannot create or refresh a keyless one (modules/database-none), so this
# one is the Azure Verified Module too, and everything that names the account reads it from there.
run "the_functions_storage_account_is_keyless" {
  command = plan

  # The account's name ends in it, and it is otherwise unknown until an apply.
  override_resource {
    target          = random_string.suffix
    override_during = plan
    values          = { result = "abc123" }
  }

  assert {
    condition     = nonsensitive(module.functions_storage.resource.body.properties.allowSharedKeyAccess) == false
    error_message = "The Functions host and its package are read with the managed identity: no shared key."
  }
  assert {
    condition     = azurerm_function_app_flex_consumption.consumer.app_settings["AzureWebJobsStorage__accountName"] == module.functions_storage.name
    error_message = "The Functions host's own storage must be the module's account."
  }
  # Seen live: left out, azurerm adds one with an account key, and the host never listens to the queue.
  assert {
    condition     = try(azurerm_function_app_flex_consumption.consumer.app_settings["AzureWebJobsStorage"], null) == ""
    error_message = "AzureWebJobsStorage must be set, and blank: azurerm otherwise adds one holding an account key, which a keyless account refuses."
  }
}

run "events_go_to_service_bus_and_no_topic_is_made_by_default" {
  command = plan

  assert {
    condition     = length(module.eventgrid) == 0
    error_message = "An Event Grid topic is made only when events_transport asks for one."
  }
  assert {
    condition     = one([for env in azurerm_container_app.events[0].template[0].container[0].env : env.value if env.name == "Events__Transport"]) == "azureservicebus"
    error_message = "The deployed default is Service Bus."
  }
  assert {
    condition     = azurerm_function_app_flex_consumption.consumer.app_settings["Events__Transport"] == "azureservicebus"
    error_message = "The Function publishes over the transport the events service does."
  }
  assert {
    condition     = length([for env in azurerm_container_app.events[0].template[0].container[0].env : env if env.name == "Events__Endpoint"]) == 0
    error_message = "Service Bus has no Events:Endpoint."
  }
}

run "event_grid_delivers_to_the_queue_the_function_reads" {
  command = plan

  variables {
    events_transport = "eventgrid"
  }

  override_resource {
    target          = azurerm_servicebus_queue.order_approved
    override_during = plan
    values          = { id = "/subscriptions/s/resourceGroups/r/providers/Microsoft.ServiceBus/namespaces/n/queues/completed" }
  }
  override_resource {
    target          = azurerm_user_assigned_identity.app
    override_during = plan
    values = {
      id           = "/subscriptions/s/resourceGroups/r/providers/Microsoft.ManagedIdentity/userAssignedIdentities/app"
      principal_id = "00000000-0000-0000-0000-000000000004"
      client_id    = "00000000-0000-0000-0000-000000000005"
    }
  }

  assert {
    condition     = length(module.eventgrid) == 1 && length(module.eventgrid[0].event_subscription_names) == 1
    error_message = "One topic per environment, with one subscription."
  }
  assert {
    condition     = local.eventgrid_topic.input_schema == "CloudEventSchemaV1_0"
    error_message = "The topic takes CloudEvents as they are."
  }
  assert {
    condition     = local.eventgrid_topic.subscription.event_delivery_schema == "CloudEventSchemaV1_0" && endswith(one(local.eventgrid_topic.subscription.filter.included_event_types), ".completed.v1")
    error_message = "The subscription delivers the completed event, still as a CloudEvent."
  }
  assert {
    condition     = local.eventgrid_topic.subscription.delivery_with_resource_identity.destination.service_bus_queue.resource_id == azurerm_servicebus_queue.order_approved.id
    error_message = "Event Grid delivers to the queue the Function already reads."
  }
  assert {
    condition     = local.eventgrid_topic.subscription.dead_letter_with_resource_identity.dead_letter_destination.storage_blob.blob_container_name == "eventgrid-dead-letter"
    error_message = "An event that cannot be delivered is kept."
  }
  assert {
    condition     = local.eventgrid_topic.sender.role_definition_id_or_name == "EventGrid Data Sender" && local.eventgrid_topic.sender.principal_id == azurerm_user_assigned_identity.app.principal_id
    error_message = "The app identity publishes; the topic has no access key."
  }
  assert {
    condition     = length([for env in azurerm_container_app.events[0].template[0].container[0].env : env if env.name == "Events__Endpoint"]) == 1
    error_message = "The events service needs the topic's address."
  }
  assert {
    condition     = azurerm_function_app_flex_consumption.consumer.app_settings["AZURE_CLIENT_ID"] == azurerm_user_assigned_identity.app.client_id
    error_message = "A Function that publishes signs in as the app identity."
  }
}
