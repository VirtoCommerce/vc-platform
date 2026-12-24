# Secret settings (`SecureString`)

A setting declared with `ValueType = SettingValueType.SecureString` (manifest `<valueType>SecureString</valueType>`) holds a value that the platform does not send to API clients.

## What the API returns

| Where | What a client gets |
| --- | --- |
| Any response that carries `ObjectSettingEntry` (settings of stores, payment, shipping and tax methods, and other entities; `api/platform/settings`) | `value` and `defaultValue` are `"********"`; `valueFingerprint` is a short fingerprint of the value |
| `api/platform/settings/v2/.../values` | the value is `"********"` |
| `api/platform/settings/v2/.../schema` | `defaultValue` is `"********"` |
| `api/platform/settings/values/{name}` | `["********"]` |

An empty value stays empty, so a client can still see that the value is not set.

Module code is not affected: services, payment gateways, jobs and xAPI read the real value in memory. Masking happens only when an API response is written. Export and import keep the real values.

## Saving

Send the mask back unchanged to keep the stored value:

- the AngularJS admin and Admin Shell show the mask in a password field; saving without touching the field keeps the value;
- a new value replaces the stored one;
- an empty value clears it.

This applies to every save path that goes through `ISettingsManager.SaveObjectSettingsAsync`, including entity saves (`DeepSaveSettingsAsync`) and settings v2. Whether a setting is secret is decided by its registered descriptor, not by the value type in the request.

## Fingerprint

`valueFingerprint` is the first 4 bytes of HMAC-SHA256 of the value, as 8 hexadecimal characters. It lets an administrator see that two values differ, or that a value changed, without seeing the value. Without the key it cannot be used to guess the value.

| Configuration | Default | Meaning |
| --- | --- | --- |
| `VirtoCommerce:SecureSettings:FingerprintEnabled` | `true` | `false` removes `valueFingerprint` from responses |
| `VirtoCommerce:SecureSettings:FingerprintKey` | empty | The fingerprint key. When empty, the platform generates a key once and keeps it in the hidden setting `VirtoCommerce.Platform.Security.SecureSettingsFingerprintKey`, so all instances of an installation show the same fingerprints. Set the same key on several installations to compare their fingerprints. |

## Guidance for module authors

- Declare credentials (API keys, client secrets, passwords, tokens) as `SecureString`. A secret stored as `ShortText` is returned as is.
- Credentials that are the same for every store are better kept in configuration (`appsettings.json`, environment variables or a key vault) and bound to options.
- Do not read a secret setting from a browser: the browser gets only the mask.
