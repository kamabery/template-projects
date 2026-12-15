# Azure Event Grid for the events slice, made only when events_transport is "eventgrid".
#
# The events service publishes to the topic instead of the queue, and the topic's subscription delivers to the same
# widget-completed queue in servicebus.tf. So the Function in functions.tf reads the event exactly as it does under
# "azureservicebus": no webhook to validate, no public endpoint, and nothing to deploy after the Function's code.
#
# The app identity is on both sides. It publishes (EventGrid Data Sender, below), and Event Grid delivers and
# dead-letters as it, with the Service Bus and storage roles it already holds. The topic's access keys are off.
#
# A new event type goes on the subscription's list, when its channel is this queue. One with a queue of its own
# needs a subscription of its own.

locals {
  eventgrid_topic = {
    input_schema = "CloudEventSchemaV1_0"

    sender = {
      role_definition_id_or_name = "EventGrid Data Sender"
      principal_id               = azurerm_user_assigned_identity.app.principal_id
      principal_type             = "ServicePrincipal"
    }

    subscription = {
      name                  = "widget-completed"
      event_delivery_schema = "CloudEventSchemaV1_0"
      filter                = { included_event_types = ["widget.completed.v1"] }

      delivery_with_resource_identity = {
        identity    = { type = "UserAssigned", user_assigned_identity = azurerm_user_assigned_identity.app.id }
        destination = { service_bus_queue = { resource_id = azurerm_servicebus_queue.order_approved.id } }
      }

      # What could not be delivered after Event Grid's own retries (24 hours), kept as blobs beside the Function's package.
      dead_letter_with_resource_identity = {
        identity = { type = "UserAssigned", user_assigned_identity = azurerm_user_assigned_identity.app.id }
        dead_letter_destination = {
          storage_blob = {
            resource_id         = module.functions_storage.resource_id
            blob_container_name = "eventgrid-dead-letter"
          }
        }
      }
    }
  }

  # What an events publisher needs to know: the transport, and the topic when there is one.
  events_publisher_settings = merge(
    { Events__Transport = var.events_transport },
    var.events_transport == "eventgrid" ? { Events__Endpoint = data.azapi_resource.eventgrid_topic[0].output.properties.endpoint } : {}
  )
}

module "eventgrid" {
  count = var.events_transport == "eventgrid" ? 1 : 0

  source  = "Azure/avm-res-eventgrid-topic/azurerm"
  version = "0.2.0"

  name      = "evgt-${local.short_name}-${var.environment}-${local.suffix}"
  location  = azurerm_resource_group.main.location
  parent_id = azurerm_resource_group.main.id

  input_schema       = local.eventgrid_topic.input_schema
  managed_identities = { user_assigned_resource_ids = [azurerm_user_assigned_identity.app.id] }

  # Public with no firewall, like every other service here (README.md, "Network").
  public_network_access = "Enabled"

  role_assignments    = { app = local.eventgrid_topic.sender }
  event_subscriptions = { widget_completed = local.eventgrid_topic.subscription }

  enable_telemetry = false
  tags             = local.tags

  # Azure checks that the identity can deliver and dead-letter when the subscription is made.
  depends_on = [
    azurerm_role_assignment.servicebus_data_owner,
    azurerm_role_assignment.functions_storage_blob_owner,
  ]
}

# The module does not say where the topic listens.
data "azapi_resource" "eventgrid_topic" {
  count = var.events_transport == "eventgrid" ? 1 : 0

  type                   = "Microsoft.EventGrid/topics@2025-02-15"
  resource_id            = module.eventgrid[0].resource_id
  response_export_values = ["properties.endpoint"]
}
