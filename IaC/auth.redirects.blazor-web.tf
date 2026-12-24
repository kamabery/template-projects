# Where Entra External ID may send a signed-in user back to: the Blazor WebAssembly host's
# RemoteAuthenticatorView callbacks (Pages/Authentication.razor). Shipped by the auth add-on only
# into a scaffold whose front end is the Blazor web host; auth.redirects.react.tf is the React
# counterpart.

resource "azuread_application_redirect_uris" "blazor_web" {
  application_id = azuread_application.spa.id
  type           = "SPA"
  redirect_uris = [
    "${local.blazor_web_url}/authentication/login-callback",
    "${local.blazor_web_url}/authentication/logout-callback",
  ]

  # Destroyed before the service principal, not beside it: Entra answers 404 for the app while that goes.
  depends_on = [azuread_service_principal.spa]
}
