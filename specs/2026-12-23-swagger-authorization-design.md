# Optional authorization for the REST API documentation — design

- **Date:** 2026-12-23
- **Work item:** VCST-7417
- **Scope:** `VirtoCommerce.Platform.Core` (one option, the documentation route prefix constant),
  `VirtoCommerce.Platform.Web` (`Swagger/`, the landing page, the default authorization policy moved out of `Startup`,
  `appsettings.json`), tests, docs

## 1. Problem

Before this change, `VirtoCommerce:Swagger:Enable` was the only control over the API documentation: it was either
public or switched off for everybody. A test or staging environment that needs Swagger for its developers and testers
therefore showed the full REST API description to anonymous visitors and scanners.

## 2. State before this change

- Swagger is served by middleware, not by endpoints: `UseSwagger` registers the documents
  (`docs/{documentName}/swagger.{json|yaml}`) and the UI (`RoutePrefix = "docs"`) in
  `Swagger/SwaggerServiceCollectionExtensions.cs`. `UseAuthorization` applies the policy of the
  matched endpoint, and the platform sets no fallback policy, so it does not protect them.
- `Startup.Configure` calls `UseSwagger` after `UseEndpoints`, and `UseAuthentication` runs earlier, in
  `ConfigureRequestPipeline`. So authentication has already run when a request reaches Swagger, and a request handled by
  an endpoint or by an earlier middleware does not reach it.
- The back office signs in with the Identity cookie, so a browser tab opened at `/docs` is authenticated.
  `SecurityController.Login` issues that cookie to a storefront customer too, before it answers `NotAllowed`. Being
  signed in is therefore not enough to tell a developer from a customer.
- `platform:developer-tools:access` already guards the API that lists the developer tools, the Swagger link included.
  `DeveloperToolsController` combines it with the default authorization policy, which rejects customers unless
  `AllowApiAccessForCustomers` is on.
- Swashbuckle marks the UI responses `private`, but sends a document without `Cache-Control` when the platform has no
  path base.

## 3. Decision

A new option, `VirtoCommerce:Swagger:RequireAuthorization` (`SwaggerPlatformOptions.RequireAuthorization`), `false` by
default. When it is on, `UseSwagger` registers `SwaggerAuthorizationMiddleware` before the document and UI middleware.

For a request whose path starts with `/docs` (`StringComparison.OrdinalIgnoreCase`), the middleware evaluates the same
policy as `DeveloperToolsController`: the default policy combined with the policy of
`platform:developer-tools:access`.

| Request | Answer |
|---|---|
| the policy succeeds | the request goes on to Swagger, which replaces `no-store` with `private` on UI files and, under a path base, on documents |
| signed in, the policy fails (no permission, or a customer while `AllowApiAccessForCustomers` is off) | `ForbidAsync` — 403 with the default cookie settings |
| no credentials | `ChallengeAsync` — a page load (`Accept` contains `text/html`) is redirected to `/?ReturnUrl=…`, any other request gets 401; a request with `X-Requested-With: XMLHttpRequest` gets 401 from the cookie handler whatever it accepts |
| a rejected bearer token, API key or Basic credential | `ChallengeAsync` — 401 |

The check sets `Cache-Control: no-store` before it evaluates the policy, so refusals carry it too. Any other path goes
on untouched.

With the option on, two more things change:

- the landing page, shown when no admin UI owns the site root, has no link to the documentation: there is no sign-in
  page to go to;
- the Swagger UI validator is switched off explicitly (`none`), because without a value Swagger UI falls back to its
  own default external validator.

### Decisions and rejected alternatives

1. **The path is compared as a string prefix, not as a path segment and not by document extension.** The Swagger
   middleware accepts more forms than the documented URLs, so a narrower check can disagree with it. Everything Swagger
   serves starts with `/docs`, and a request reaches the check only when no endpoint handled it, so the wide prefix
   takes nothing from a feature that maps an endpoint. An unknown path under the prefix answers with a challenge
   instead of 404.
2. **The policy of the Developer Tools API, not a new permission and not a configurable one.** Whoever sees the Swagger
   link in Developer Tools can open it, and nobody else. Checking the permission alone would admit a customer who holds
   it. A configurable permission can be added when somebody needs it.
3. **Off by default.** Client generators and CI jobs read the documents anonymously today; turning the check on for
   them would be a breaking change.
4. **Middleware, not `MapSwagger` with `RequireAuthorization`.** Mapping endpoints only when the option is on would mean
   two registrations with different route matching to maintain.
5. **Shared caches may not keep an answer under the prefix, a refusal included.** A shared cache could otherwise keep a
   document requested by an authorized user and serve it to an anonymous one, or keep a sign-in redirect and send an
   authorized user back to signing in.
6. **401 instead of the redirect for anything but a page load.** A script would follow the redirect and take an HTML
   page with status 200 for the document. Swagger UI with an expired session would show a parser error above the
   operations of the previous document. The rule sits in the Swagger middleware and not in the shared cookie handler, so
   nothing outside the documentation changes.

## 4. Out of scope

- GraphQL Playground and schema introspection: `VirtoCommerce:GraphQLPlayground:Enable` controls both.
- `/swagger/*` static files (styles, the logo and the page template): they hold no API data.
- The backport to earlier stable versions.

## 5. Acceptance criteria

| # | Criterion | Check |
|---|---|---|
| 1 | WHEN the option is on and a request without credentials reaches Swagger under the `/docs` prefix, THEN the platform SHALL answer a page load (`Accept` contains `text/html`, no `X-Requested-With: XMLHttpRequest`) with 302 to `/?ReturnUrl=…` and any other request with 401, both without documentation content | test (a challenge, no content); E2E (302 and its location, 401) |
| 2 | WHEN the option is on and a signed-in user fails the Developer Tools policy (no permission, or a customer while `AllowApiAccessForCustomers` is off), THEN the platform SHALL answer 403 with the default cookie settings, and no documentation content | test (a forbid, no content); E2E (403) |
| 3 | WHEN the option is on and an authorized user requests a document, THEN the response SHALL forbid shared caching | test |
| 4 | WHEN the option is on and a user with the permission, or an administrator, opens `/docs` directly or from Developer Tools, THEN the platform SHALL serve the UI and the documents | E2E |
| 5 | WHEN an anonymous browser opens `/docs` and the user signs in with a password to the AngularJS admin UI at the site root, THEN the browser SHALL return to `/docs` | E2E |
| 6 | WHILE the option is off or absent, THE platform SHALL answer `/docs/index.html` and `/docs/PlatformUI/swagger.json` with 200 without credentials | E2E |
| 7 | THE platform SHALL answer a password grant at `/connect/token`, storefront registration, an anonymous `/graphql` query and `/health` with the same status codes with the option on and off | E2E |
| 8 | WHILE `Swagger:Enable` is `false`, THE platform SHALL answer `/docs/index.html` with 404, whatever `RequireAuthorization` says | E2E |
| 9 | WHILE the option is on, THE landing page SHALL have no link to the documentation | E2E |
| 10 | THE option SHALL be listed in `appsettings.json` and described in `docs/user-guide/configuration-settings.md` and `docs/developer-guide/swagger-endpoints.md`, and the landing page sentence in `docs/developer-guide/admin-ui.md` SHALL name it | review |
| 11 | WHILE the option is on, THE Swagger UI page configuration SHALL switch the external validator off | test (a check on localhost proves nothing: Swagger UI never calls the validator for a localhost address) |
| 12 | WHEN the option is on and a request to `/docs/index.html` carries a rejected bearer token, API key or Basic credential, THEN the platform SHALL answer 401 | E2E |

## 6. Non-functional

- **Performance:** one string comparison per request that no endpoint handled; nothing when the option is off.
- **Security:** the check fails closed: a request passes only on a successful authorization result.
- **Multi-tenancy:** none.
- **External contracts:** none.

## 7. Compatibility

The option is additive. An older platform version ignores the key, so `/docs` stays public there: upgrade the platform
before relying on it. With the option on:

- Anything that reads the documents without a browser has to send a bearer token, an API key or Basic credentials of an
  account that passes the policy. Without credentials it gets 401.
- Where no admin UI is served at the site root, there is no sign-in page behind the redirect.
- The return to `/docs` after sign-in depends on the admin UI: external sign-in and other admin UIs may open their home
  page instead.
- A CDN that cached `/docs` while it was public keeps serving it: purge it when switching the option on, under
  `/apps/{appId}/docs` of an `Endpoint` admin UI too.
- The option is read at startup: restart the platform after changing it.

## 8. Tests

**Rule.** *Test only a branch whose failure is silent and harmful: data (a duplicate, a lost or wrong value, an item left in a
wrong state), security or privacy (another role, another person's data, a token leak), a lost message the person needs,
or another harm the spec names. Loud or harmless failures get no test; E2E covers them. A surviving mutant alone is not
a reason. A bug's reproducer is the exception: every bug gets one, loud or silent.*

| Branch | Existing coverage | New test |
|---|---|---|
| An anonymous request gets the documentation although the option is on: the option is not read, the check is registered after Swagger, or a path form is missed | none — searched `tests/` for `swagger` and `/docs`: no test sends a request through `UseSwagger`; challenge and forbid answers of the cookie handler are covered by `ApiCookieRedirectHandlerTests` | one theory through the real `UseSwagger` with the option on, set in configuration and read by the platform's `AddSwagger` registration, over the UI and document paths, letter case and unusual endings included: a challenge and no documentation content |
| A signed-in user who fails the policy gets the documentation: no permission, or a customer who holds it | none — same search; `DefaultPermissionAuthorizationHandlerTests` covers what the permission handler grants, not a missing permission | one theory with two users, against the platform's own default policy: 403 and no documentation content |
| A document served to an authorized user can be stored by a shared cache | none — same search | one test: the document response carries `Cache-Control: no-store` |
| With the option on, Swagger UI sends the address of the protected environment to an external validator | none — same search | one test: the UI page configuration carries `"validatorUrl":"none"` |
