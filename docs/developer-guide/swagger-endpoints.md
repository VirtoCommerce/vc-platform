# Swagger/OpenApi

Swagger UI allows anyone — be it your development team or your end consumers — to visualize and interact with the Virto Commerce REST API’s resources without having any of the implementation logic in place.

It’s automatically generated from Virto Commerce Modules, with the visual documentation making it easy for back end implementation and client side consumption.

## Swagger UI

Swagger UI available in Admin portal by `/docs` path.

Ex: `https://{admin-portal-domain-url}/docs`

![](../media/swagger-ui.png) 

## Platform endpoint
Complete Swagger/OpenApi endpoints for all modules in platform available by `/docs/PlatformUI/swagger.json` path.

## Module endpoint
Swagger/OpenApi endpoints for a module resides at urls like `/docs/{module-id}/swagger.json`.

Example: `https://{admin-portal-domain-url}/docs/VirtoCommerce.Orders/swagger.json`

## Disable Swagger UI
By default, Swagger UI is active. But it can be disabled by [application settings](../user-guide/configuration-settings.md) in VirtoCommerce::Swagger node.

## Require authorization
Set `VirtoCommerce:Swagger:RequireAuthorization` to `true` (default is `false`) to keep Swagger UI and the documents under `/docs` away from anonymous visitors.

With the option on, access requires an administrator or a user with the `platform:developer-tools:access` permission. Customer accounts are refused unless API access for customers is allowed. Scripts and other tools that read the documents have to send a bearer token, an API key or Basic credentials of an account that passes the check. A request without credentials is redirected, and the redirect leads to an HTML page with status 200 instead of the document. A request with the `X-Requested-With: XMLHttpRequest` header gets 401 instead of the redirect.

If a CDN cached `/docs` while it was public, purge it when you switch the option on. The same documents are also served under `/apps/{appId}/docs` of an `Endpoint` admin UI, such as `/apps/platform/docs`, so purge both forms. See the "Reverse proxies and WAFs" note in [Admin UIs](admin-ui.md).

The option is read at startup, so restart the platform after you change it. A platform version without the option ignores the setting and `/docs` stays public. Check the result in a private browser window: `/docs` must not open Swagger UI, and `/docs/PlatformUI/swagger.json` must not return the document. Behind a CDN, check `/apps/{appId}/docs/PlatformUI/swagger.json` too.
