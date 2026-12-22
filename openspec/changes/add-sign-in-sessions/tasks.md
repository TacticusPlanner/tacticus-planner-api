## 1. Session storage

- [ ] 1.1 Add `auth_sessions` and `data_protection_keys` with their migration.
- [ ] 1.2 Add the ticket store: hashed key, encrypted ticket, renewal, removal, clean-up of ended sessions.
- [ ] 1.3 Keep the Data Protection keys in the database, encrypted with the column encryption key.

## 2. Sign-in

- [ ] 2.1 Add the `SignIn` options, the cookie and OpenID Connect schemes, and the scheme selection by header.
- [ ] 2.2 Build the session identity from the validated access token.
- [ ] 2.3 Add `auth/login`, `auth/session` and `auth/logout`, the outcome redirects, and the `SignInSessions` flag.
- [ ] 2.4 Allow credentials in CORS and vary private responses by cookie.
- [ ] 2.5 End the account's sessions on purge.

## 3. Tests and docs

- [ ] 3.1 Integration tests: callback, existing profile, failures, return path, missing header, expiry and renewal, sign-out, purge, storage contents.
- [ ] 3.2 Document the settings in README; check the regenerated OpenAPI artifact.
- [ ] 3.3 Run format, build and the affected tests.
