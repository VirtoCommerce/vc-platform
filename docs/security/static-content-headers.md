# Static content headers

The platform serves the files of its `wwwroot` folder as static files. With the file system providers, uploaded content and asset files live there too (`~/cms-content` by default, assets under `~/assets` or the content folder).

Files served from these folders get two response headers:

| Header | Value | Effect |
|---|---|---|
| `X-Content-Type-Options` | `nosniff` | The browser uses the declared content type and does not guess another one. |
| `Content-Security-Policy` | `sandbox` | A document opened from the folder runs no script and gets an opaque origin. |

Images, styles, fonts and downloads are not affected: the policy applies only when a file is opened as a document. Storefronts that load images or files from these folders keep working.

## Configuration

The folders are request paths, set in `VirtoCommerce:StaticFilesSandboxPaths`:

```json
"VirtoCommerce": {
  "StaticFilesSandboxPaths": [ "/cms-content", "/assets" ]
}
```

- Not set: the defaults `/cms-content` and `/assets` apply.
- A list: replaces the defaults. Add the request path of every folder that holds uploaded files, for example a custom `PublicUrl` of a file system provider.
- An empty list (`[]`): no folder gets the headers.

Files stored in Azure Blob Storage or another external store are served by that store and are not affected by this setting; set equivalent headers there if the store serves files from a domain shared with the platform.
