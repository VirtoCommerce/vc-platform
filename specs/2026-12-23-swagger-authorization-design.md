# Optional authorization for the REST API documentation — design

- **Date:** 2026-12-23
- **Work item:** VCST-7417
- **Status:** Draft, pending review
- **Scope:** `VirtoCommerce.Platform.Core` (one option), `VirtoCommerce.Platform.Web` (`Swagger/`), docs

## 1. Problem

`VirtoCommerce:Swagger:Enable` is the only control over the API documentation: it is either public or switched off
for everybody. A test or staging environment that needs Swagger for its developers and testers therefore shows the
full REST API description to anonymous visitors and scanners.

## 2. Current state

- Swagger is served by middleware, not by endpoints: `UseSwagger` registers the documents
  (`docs/{documentName}/swagger.{json|yaml}`) and the UI (`RoutePrefix = "docs"`) in
  `Swagger/SwaggerServiceCollectionExtensions.cs`. `UseAuthorization` acts on endpoints, so it never protects them.
- `Startup.Configure` calls `UseSwagger` after `UseEndpoints`, and `UseAuthentication` runs earlier, in
  `ConfigureRequestPipeline`. So `HttpContext.User` is already set when a request reaches Swagger, and a request that
  matched an endpoint never reaches it.
- The back office signs in with the Identity cookie, so a browser tab opened at `/docs` is authenticated.
  `SecurityController.Login` issues that cookie to a storefront customer too, before it answers `NotAllowed`. Being
  signed in is therefore not enough to tell a developer from a customer.
- `platform:developer-tools:access` already guards the API that lists the developer tools, the Swagger link included.

## 3. Decision

A new option, `VirtoCommerce:Swagger:RequireAuthorization` (`SwaggerPlatformOptions.RequireAuthorization`), `false` by
default. When it is on, `UseSwagger` registers `SwaggerAuthorizationMiddleware` before the document and UI middleware.

For a request whose path starts with `/docs`, ignoring case, the middleware checks `platform:developer-tools:access`
through `IAuthorizationService` with `PermissionAuthorizationRequirement`:

| User | Answer |
|---|---|
| has the permission, or is an administrator | the request goes on to Swagger |
| signed in without the permission | `ForbidAsync` — 403 |
| anonymous | `ChallengeAsync` — the platform's usual answer: a redirect to the sign-in page for a browser, 401 for an AJAX request |

Any other path goes on untouched.

### Decisions and rejected alternatives

1. **The path is compared as a string prefix, not as a path segment and not by document extension.** The Swagger
   middleware accepts more forms than the documented URLs, so a narrower check can disagree with it. Everything Swagger
   serves starts with `/docs`, and a request reaches the check only when no endpoint handled it, so the wide prefix
   takes nothing from other features.
2. **An existing permission, not a new one and not a configurable one.** Whoever sees the Swagger link in Developer
   Tools can open it. A configurable permission can be added when somebody needs it.
3. **Off by default.** Client generators and CI jobs read the documents anonymously today; turning the check on for
   them would be a breaking change.
4. **Middleware, not `MapSwagger` with `RequireAuthorization`.** Endpoints would change the route template and the
   matching for every installation, the ones that leave the option off included.

## 4. Out of scope

- GraphQL Playground and schema introspection: `VirtoCommerce:GraphQLPlayground:Enable` controls both.
- `/swagger/*` static files (styles and the logo): they hold no API data.
- The link to the documentation on the platform landing page stays; it leads to the sign-in page.
- The backport to earlier stable versions.

## 5. Acceptance criteria

| # | Criterion | Check |
|---|---|---|
| 1 | WHEN the option is on and an anonymous request targets any path under the `/docs` prefix, THEN the platform SHALL answer with a challenge and no documentation content | test |
| 2 | WHEN the option is on and a signed-in user without `platform:developer-tools:access` requests such a path, THEN the platform SHALL answer 403 | test |
| 3 | WHEN the option is on and a user with the permission, or an administrator, opens `/docs`, THEN the platform SHALL serve the UI and the documents | E2E |
| 4 | WHEN an anonymous browser opens `/docs` and then signs in to the back office, THEN the browser SHALL return to `/docs` | E2E |
| 5 | WHILE the option is off or absent, THE platform SHALL serve `/docs` to anonymous requests as before | E2E |
| 6 | THE platform SHALL answer `/connect/token`, registration, anonymous `/graphql` and `/health` the same way with the option on and off | E2E |
| 7 | WHILE `Swagger:Enable` is `false`, THE platform SHALL answer `/docs` as before, whatever `RequireAuthorization` says | E2E |
| 8 | THE option SHALL be described in `docs/user-guide/configuration-settings.md` and `docs/developer-guide/swagger-endpoints.md` | review |

## 6. Non-functional

- **Performance:** one string comparison per request that no endpoint handled; nothing when the option is off.
- **Security:** the check fails closed: a request passes only on a successful authorization result.
- **Multi-tenancy:** none.
- **External contracts:** none; no external system is called.

## 7. Compatibility

The option is additive. An older platform version ignores the key, so `/docs` stays public there: upgrade the platform
before relying on it. With the option on, anything that reads the documents anonymously has to send a bearer token, an
API key or Basic credentials of an account with the permission. Where the admin UI is switched off there is no sign-in
page, so only those credentials work.

## 8. Tests

**Rule.** *Test only a branch whose failure is silent and harmful: data (a duplicate, a lost or wrong value, an item left in a
wrong state), security or privacy (another role, another person's data, a token leak), a lost message the person needs,
or another harm the spec names. Loud or harmless failures get no test; E2E covers them. A surviving mutant alone is not
a reason. A bug's reproducer is the exception: every bug gets one, loud or silent.*

| Branch | Existing coverage | New test |
|---|---|---|
| An anonymous request gets the documentation although the option is on: the option is not read, or a path form is missed | none — searched `tests/` for `swagger` and `/docs`: only the landing page link and the switched-off admin UI are covered | one theory over the UI and document paths, letter case and unusual endings included: the answer is a challenge and the next middleware is not reached |
| A signed-in user without the permission gets the documentation | none — same search | one test: 403 and the next middleware is not reached |
