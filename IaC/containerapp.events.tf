variable "events_transport" {
  description = "How the events service publishes its integration event. \"azureservicebus\", the default, publishes to the queue in servicebus.tf, where the Function in functions.tf consumes it. \"eventgrid\" publishes to the topic in eventgrid.tf, which delivers to that same queue. \"local\" keeps it in-process on Wolverine's durable local queues, backed by the event store's own outbox tables, and leaves the Function idle."
  type        = string
  default     = "azureservicebus"

  validation {
    condition     = contains(["local", "azureservicebus", "eventgrid"], var.events_transport)
    error_message = "events_transport must be \"local\", \"azureservicebus\" or \"eventgrid\"."
  }
}

variable "events_max_replicas" {
  description = "Maximum events replicas. The projection daemon runs HotCold - one node holds the lease - so scaling out is safe. Ignored on the SQLite branch, which is pinned to 1."
  type        = number
  default     = 2
}

resource "azurerm_container_app" "events" {
  # The events slice needs Container Apps; guards.tf refuses it under appservice-free.
  count = local.on_appservice ? 0 : 1

  name                         = local.events_app_name
  container_app_environment_id = local.container_app_environment_id
  resource_group_name          = azurerm_resource_group.main.name
  revision_mode                = "Single"
  tags                         = local.tags

  # The image is pulled as soon as the app is created, so its identity must hold AcrPull by then (J-070).
  depends_on = [azurerm_role_assignment.acr_pull]

  identity {
    type         = "UserAssigned"
    identity_ids = [azurerm_user_assigned_identity.app.id]
  }

  registry {
    server   = local.registry_login_server
    identity = azurerm_user_assigned_identity.app.id
  }

  secret {
    name                = "eventstore-connection"
    key_vault_secret_id = module.database.eventstore_connection_secret_id
    identity            = azurerm_user_assigned_identity.app.id
  }

  # Internal, not external. Nothing outside the environment calls this service directly; the API
  # reaches it at local.events_internal_url. Flip external_enabled to true if the orders endpoints
  # should be public.
  ingress {
    external_enabled           = false
    target_port                = local.api_port
    transport                  = "auto"
    allow_insecure_connections = false

    traffic_weight {
      latest_revision = true
      percentage      = 100
    }
  }

  template {
    # Not zero. The projection daemon and the outbox both need a running process: scaling to zero
    # stops projections advancing and leaves committed-but-undispatched messages sitting until
    # something else wakes the service up.
    min_replicas = 1
    max_replicas = module.database.single_writer ? 1 : var.events_max_replicas

    dynamic "volume" {
      for_each = module.database.volumes

      content {
        name         = volume.value.name
        storage_name = volume.value.storage_name
        storage_type = volume.value.storage_type
      }
    }

    container {
      name   = "events"
      image  = local.events_image
      cpu    = 0.5
      memory = "1Gi"

      env {
        name  = "ASPNETCORE_ENVIRONMENT"
        value = "Production"
      }

      env {
        name        = "ConnectionStrings__eventstore"
        secret_name = "eventstore-connection"
      }

      # Events__Transport, and Events__Endpoint when there is a topic (eventgrid.tf).
      dynamic "env" {
        for_each = local.events_publisher_settings

        content {
          name  = env.key
          value = env.value
        }
      }

      # Read by src/shared/Messaging/ServiceBusTransport.cs: set means the real namespace, unset means
      # the local emulator. The service authenticates with the same managed identity, so there is no
      # connection string to carry.
      env {
        name  = "AzureServiceBus__FullyQualifiedNamespace"
        value = "${azurerm_servicebus_namespace.main.name}.servicebus.windows.net"
      }

      env {
        name  = "AZURE_CLIENT_ID"
        value = azurerm_user_assigned_identity.app.client_id
      }

      env {
        name  = "APPLICATIONINSIGHTS_CONNECTION_STRING"
        value = azurerm_application_insights.main.connection_string
      }

      dynamic "volume_mounts" {
        for_each = module.database.volume_mounts

        content {
          name = volume_mounts.value.name
          path = volume_mounts.value.path
        }
      }

      # /alive, as the API's probes (see api_probe_path in locals.tf): not /health, which includes the
      # database check, and not /openapi/v1.json, which is traced.
      liveness_probe {
        transport = "HTTP"
        port      = local.api_port
        path      = local.api_probe_path
      }

      readiness_probe {
        transport = "HTTP"
        port      = local.api_port
        path      = local.api_probe_path
      }
    }
  }

  lifecycle {
    precondition {
      condition     = var.include_events
      error_message = "Set include_events = true in envs/<environment>.tfvars. The event store database is created by the database module, and without that flag there is no eventstore connection secret for this app to reference."
    }
  }
}

moved {
  from = azurerm_container_app.events
  to   = azurerm_container_app.events[0]
}

output "events_internal_url" {
  description = "Where the API reaches this service. Internal to the Container Apps environment; not routable from outside it."
  value       = local.events_internal_url
}
