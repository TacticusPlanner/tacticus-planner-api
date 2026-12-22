## 1. Session storage

- [x] 1.1 Add `sign_in_sessions` and `data_protection_keys` with their migration.
- [x] 1.2 Add the ticket store: hashed key, encrypted ticket, renewal, removal, clean-up of ended sessions.
- [x] 1.3 Keep the Data Protection keys in the database, encrypted with the column encryption key.

## 2. Sign-in

- [x] 2.1 Add the `SignIn` options, the cookie and OpenID Connect schemes, and the scheme selection by header.
- [x] 2.2 Build the session identity from the validated access token.
- [x] 2.3 Add `auth/login`, `auth/session` and `auth/logout`, the outcome redirects, and the `SignInSessions` flag.
- [x] 2.4 Allow credentials in CORS and vary private responses by cookie.
- [x] 2.5 End the account's sessions on purge.

## 3. Tests and docs

- [x] 3.1 Integration tests: callback, existing profile, failures, return path, missing header, expiry and renewal, sign-out, purge, storage contents.
- [x] 3.2 Document the settings in README; check the regenerated OpenAPI artifact.
- [x] 3.3 Run format, build and the affected tests.
