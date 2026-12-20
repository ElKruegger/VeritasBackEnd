# Véritas — Backend API

[![CI](https://github.com/ElKruegger/VeritasBackEnd/actions/workflows/ci.yml/badge.svg?branch=developer)](https://github.com/ElKruegger/VeritasBackEnd/actions/workflows/ci.yml)

REST API for **Véritas**, a luxury menswear and lifestyle e-commerce platform (tailoring, footwear, watches, accessories and fragrances).

Built with ASP.NET Core on .NET 10 following a layered Clean Architecture, backed by PostgreSQL on Supabase.

## Tech stack

| Concern | Choice |
|---|---|
| Runtime / framework | .NET 10, ASP.NET Core Web API (controllers) |
| Persistence | PostgreSQL (Supabase), Entity Framework Core 10 + Npgsql |
| Authentication | Custom JWT (HS256) in httpOnly cookies, refresh-token rotation with reuse detection |
| Authorization | Role-based policies (`Customer`, `Admin`) |
| Validation | FluentValidation, executed by a global action filter |
| Logging | Serilog (structured, console sink) |
| API documentation | OpenAPI document + Scalar UI (development only) |
| Images | Supabase Storage (public bucket), metadata in `ProductImages` |
| Email | Brevo transactional API over HTTPS (email confirmation, order receipts) |
| Testing | xUnit v3 on Microsoft.Testing.Platform, NSubstitute, Shouldly |
| CI | GitHub Actions, Dependabot |

## Solution layout

```
LuxuryStore-Backend/            (repository root)
├── LuxuryStore.Domain          Entities and enums. No dependencies.
├── LuxuryStore.Application     DTOs, service and repository interfaces, services,
│                               mapping, FluentValidation validators.
├── LuxuryStore.Infrastructure  EF Core DbContext, configurations, migrations,
│                               repositories, JWT issuing, storage URL resolver,
│                               catalog seeder.
├── LuxuryStore-Backend         API host: controllers, Program.cs, middleware,
│                               filters, authorization policies.
├── LuxuryStore.UnitTests       Unit tests for the Application and
│                               Infrastructure layers.
└── LuxuryStore.IntegrationTests  Security tests against the whole API and a
                                real PostgreSQL (Testcontainers).
```

Dependencies point inwards only: API → Application/Infrastructure → Domain. Application never references Infrastructure.

## Getting started

### Prerequisites

- .NET 10 SDK
- `dotnet-ef` CLI: `dotnet tool install --global dotnet-ef`
- A PostgreSQL database (a Supabase project, using the **Session Pooler** connection string)
- A trusted local HTTPS certificate: `dotnet dev-certs https --trust` (auth cookies are `Secure`)

### Local secrets

Secrets are never committed. Set them with user-secrets from the `LuxuryStore-Backend` project folder:

```bash
cd LuxuryStore-Backend
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "<supabase session pooler connection string>"
dotnet user-secrets set "Jwt:SigningKey" "<random value, at least 32 bytes>"
# Checkout (optional: without them the API runs and checkout answers 503)
dotnet user-secrets set "Stripe:SecretKey" "<sk_test_... from the Stripe dashboard>"
dotnet user-secrets set "Stripe:WebhookSecret" "<whsec_... printed by stripe listen>"
```

A suitable signing key can be generated in PowerShell with:

```powershell
[Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(48))
```

### Database

Run from the repository root:

```bash
# Inspect which migrations are applied ("(Pending)" marks the ones that are not)
dotnet ef migrations list --project LuxuryStore.Infrastructure --startup-project LuxuryStore-Backend

# Apply all pending migrations
dotnet ef database update --project LuxuryStore.Infrastructure --startup-project LuxuryStore-Backend

# Load the demo catalog (idempotent: existing rows are never modified)
dotnet run --project LuxuryStore-Backend -- --seed
```

### Run

```bash
dotnet run --project LuxuryStore-Backend --launch-profile https
```

- API: `https://localhost:7214/api/v1`
- Interactive documentation (development only): `https://localhost:7214/scalar`
- Health check: `https://localhost:7214/health`

## Testing

```bash
dotnet test
```

`global.json` opts `dotnet test` into Microsoft.Testing.Platform, which xUnit v3 requires on the .NET 10 SDK.

The unit test suite runs without a database or network and covers:

- **Validation rules**: slugs, SKUs, prices, password policy, image paths (including path traversal attempts) and catalog query parameters.
- **Authentication**: email normalization, password hashing, generic login errors, deactivated accounts, refresh-token rotation, reuse detection that revokes every session, and idempotent logout.
- **Catalog services**: duplicate slugs, missing brands, image ordering and ownership checks.
- **Mapping**: effective variant price, gallery order and primary image selection.
- **Security primitives**: JWT claims, algorithm and lifetime, minimum signing-key length, refresh-token hashing.
- **Image URL resolution**: bucket URLs, escaping and placeholders.

### Security integration tests

`LuxuryStore.IntegrationTests` starts the real API in memory (`WebApplicationFactory<Program>`: the same middleware, authentication, rate limits and CSRF check as production) against a throwaway PostgreSQL that [Testcontainers](https://dotnet.testcontainers.org/) runs in Docker, migrated and seeded like a deploy. Docker must be running. Stripe is never called: a fake gateway makes up payment pages, while webhook signatures are checked by the real code. No email leaves the machine either: they land in an in-memory outbox, where the tests read them and open their links.

```bash
dotnet test --project LuxuryStore.IntegrationTests
```

Each test plays an attacker over real HTTP and then checks the database, not just the status code:

- **Access control**: every endpoint outside an explicit public list requires a signed-in user (read from the endpoint metadata, so a new controller without `[Authorize]` fails the tests), answers 401 to anonymous visitors, and every admin endpoint answers 403 to customers.
- **IDOR**: another customer's orders, addresses and bag lines answer 404, exactly like ids that don't exist, and stay unchanged.
- **Privilege escalation**: asking for the Admin role at sign-up, editing the role in the token, `alg: none` tokens and tokens signed with another key.
- **Price tampering**: prices and totals sent by the client are ignored; the order and the payment page use the catalog's prices. Nonsense quantities (0, negative, overflow, decimals, strings) are refused.
- **Forged payments**: unsigned, wrongly signed, edited and replayed webhooks are refused; a genuine signature with the wrong amount or another payment page leaves the order unpaid.
- **CSRF**: state changes from another site's Origin or Referer are refused, including logout.
- **Brute force**: the per-IP rate limit, an account lockout that holds across many IPs, and identical answers for a locked account, a wrong password and an unknown email.
- **SQL injection**: injection payloads and LIKE wildcards in the catalog search are only searched for.
- **Email confirmation**: checkout is refused until the emailed link is opened; made-up, expired and replaced links confirm nothing; one customer's link never confirms another; only a hash of the token is stored; a paid order gets exactly one receipt even when Stripe repeats the event.

## Continuous integration

Every pull request into `developer` or `main`, and every push to those branches, runs the [CI workflow](.github/workflows/ci.yml):

1. Restore and build the solution in Release configuration.
2. Run the unit test suite.
3. Run the security integration tests (Docker is available on the GitHub runner).
4. Audit direct and transitive NuGet packages; the run fails on any High or Critical vulnerability.

Dependabot opens weekly pull requests for NuGet packages and GitHub Actions, and each of them goes through the same pipeline.

## Continuous deployment

When CI finishes green on a push to `main`, the [CD workflow](.github/workflows/cd.yml) runs:

1. **Build** the Docker image once and push it to GitHub Container Registry as `ghcr.io/<owner>/veritas-api:sha-<commit>` (plus `latest`).
2. **Migrate**: run that same image with `--migrate` against the production database. A failed migration exits non-zero and stops the pipeline.
3. **Deploy**: call the Render deploy hook with `imgURL` set to that same image tag.

The schema and the running code therefore always come from the same build. Pull requests never deploy.

### One-time setup

**GitHub** (Settings → Environments → `production`), environment secrets:

| Secret | Value |
|---|---|
| `SUPABASE_CONNECTION_STRING` | Npgsql connection string for the Supabase **session pooler** (`Host=aws-0-<region>.pooler.supabase.com;Port=5432;Database=postgres;Username=postgres.<project-ref>;Password=...;SSL Mode=Require;Gss Encryption Mode=Disable`). The direct `db.<ref>.supabase.co` host is IPv6-only and unreachable from GitHub-hosted runners. |
| `RENDER_DEPLOY_HOOK_URL` | Render service → Settings → Deploy Hook |

Required reviewers can be added to the environment to make every production deploy wait for a manual approval.

**GHCR**: after the first run, the `veritas-api` package appears under the owner's Packages. Either make it public, or add a registry credential in Render (GitHub username + a personal access token with `read:packages`).

**Render**: create a *Web Service* from an *existing image* (`ghcr.io/<owner>/veritas-api:latest`), turn auto-deploy off (the pipeline deploys), and set:

| Setting | Value |
|---|---|
| Health check path | `/health` |
| `PORT` | `8080` |
| `ConnectionStrings__DefaultConnection` | Same session-pooler connection string as above (the transaction pooler on port 6543 would require disabling Npgsql's prepared statements) |
| `Jwt__SigningKey` | Random value, at least 32 bytes |
| `FRONTEND_URL` | Deployed frontend origin(s), comma-separated |
| `STOREFRONT_PROXY_SECRET` | Random value, at least 32 characters; the same value is set on the storefront (Vercel) |
| `Storage__PublicBaseUrl` | Public URL of the `product-images` bucket |

**Keeping it awake**: Render's free instances sleep after 15 minutes idle. The `Keep API warm` workflow requests the API every 10 minutes once the repository variable `API_PUBLIC_URL` (the Render URL) is set.

### Running it by hand

```
docker build -t veritas-api .
docker run --rm -e ConnectionStrings__DefaultConnection="..." veritas-api --migrate
```

## Configuration

| Key | Environment variable | Purpose |
|---|---|---|
| `ConnectionStrings:DefaultConnection` | `ConnectionStrings__DefaultConnection` | PostgreSQL connection string (secret) |
| `Jwt:SigningKey` | `Jwt__SigningKey` | HS256 signing key, minimum 32 bytes (secret) |
| `Jwt:Issuer`, `Jwt:Audience` | `Jwt__Issuer`, `Jwt__Audience` | Token issuer and audience |
| `Jwt:AccessTokenMinutes`, `Jwt:RefreshTokenDays` | — | Token lifetimes (default 15 minutes / 14 days) |
| `Cors:AllowedOrigins` | `FRONTEND_URL` (comma-separated) | Origins allowed to call the API with credentials |
| `Storage:PublicBaseUrl` | `Storage__PublicBaseUrl` | Public URL of the `product-images` bucket |
| `STOREFRONT_PROXY_SECRET` | `STOREFRONT_PROXY_SECRET` | Shared with the storefront; proves a request was relayed by it, so the visitor IP it reports is used for rate limiting (secret, optional locally) |
| `Stripe:SecretKey` | `Stripe__SecretKey` | Stripe API key, test mode `sk_test_...` (secret) |
| `Stripe:WebhookSecret` | `Stripe__WebhookSecret` | Signing secret of the Stripe webhook endpoint, `whsec_...` (secret) |
| `Stripe:StorefrontUrl` | `Stripe__StorefrontUrl` | Where Stripe sends the customer back; defaults to the first `FRONTEND_URL` |
| `Email:BrevoApiKey` | `Email__BrevoApiKey` | Brevo API key, `xkeysib-...` (secret). Without it nothing is sent: in Development each email is written to the log instead, links included |
| `Email:FromAddress`, `Email:FromName` | `Email__FromAddress`, `Email__FromName` | The sender; the address must be verified in Brevo |
| `Email:StorefrontUrl` | `Email__StorefrontUrl` | Where the links in emails point; defaults to the first `FRONTEND_URL` |

When `Storage:PublicBaseUrl` is empty, product images resolve to neutral placeholders that display each image's alt text, so the catalog renders before real photography is uploaded.

## API overview

All routes are versioned under `/api/v1`.

| Area | Endpoints | Access |
|---|---|---|
| Auth | `POST /auth/register`, `POST /auth/login`, `POST /auth/refresh`, `POST /auth/logout`, `POST /auth/confirm-email`, `GET /auth/me`, `POST /auth/resend-confirmation` | Public (rate-limited) / authenticated for `me` and `resend-confirmation` |
| Cart | `GET /cart`, `POST /cart/items`, `PUT /cart/items/{id}`, `DELETE /cart/items/{id}` | Public: a guest bag (httpOnly `cart_token` cookie) or the signed-in customer's; merged on sign-in |
| Addresses | `GET /addresses`, `POST /addresses`, `PUT /addresses/{id}`, `DELETE /addresses/{id}` | Authenticated (own address book) |
| Checkout | `POST /checkout` | Authenticated, rate-limited per user |
| Orders | `GET /orders` (paid orders, paged), `GET /orders/{id}` | Authenticated (own orders) |
| Payments | `POST /payments/stripe/webhook` | Stripe only (signature-verified, not in the OpenAPI document) |
| Brands | `GET /brands`, `GET /brands/{id}` · `POST`, `PUT`, `DELETE` | Reads public · writes `Admin` |
| Categories | `GET /categories`, `GET /categories/{id}` · `POST`, `PUT`, `DELETE` | Reads public · writes `Admin` |
| Products | `GET /products` (filters: `brandId`, `categoryId`, `minPrice`, `maxPrice`, `search`, `sizes`, `inStock`; `sort`; paging), `GET /products/filters`, `GET /products/{id}/related`, `GET /products/{id}`, `GET /products/slug/{slug}` · `POST`, `PUT`, `DELETE` | Reads public · writes `Admin` |
| Variants | `POST /products/{id}/variants`, `PUT`/`DELETE /products/{id}/variants/{variantId}` | `Admin` |
| Images | `POST /products/{id}/images`, `DELETE /products/{id}/images/{imageId}` | `Admin` |

Errors use RFC 9457 Problem Details. Validation failures return `400` with an `errors` dictionary keyed by property name.

### Catalog browsing

```
GET /api/v1/products?categoryId=...&sort=priceAsc&sizes=UK 8&sizes=UK 9&inStock=true&search=oxford
```

- `sort`: `name` (default), `priceAsc`, `priceDesc`, `newest`. Every order ends with the product id, so paging is stable.
- `sizes`: variant labels as returned by `/products/filters`; repeat the parameter for several (max 20). A product matches when it has an active variant in one of them.
- `inStock`: only products with an active variant in stock — in one of the requested sizes when `sizes` is set.
- `search`: matches the product name or the brand name, case-insensitive; `%` and `_` are searched literally.
- Every listing item has `inStock`, so the grid can show a sold-out badge.
- Price filters and price sorting use the product's `basePrice`, not variant price overrides.

`GET /api/v1/products/filters?categoryId=&brandId=&search=` returns what can be filtered on in that slice: `brands` (ignoring `brandId`, so the other brands stay selectable), `sizes` in natural order (`UK 7` before `UK 10`) and the `minPrice`/`maxPrice` range.

`GET /api/v1/products/{id}/related?limit=4` returns up to `limit` (1–12) active products of the same category, same brand first, then newest; `404` for an unknown or inactive product.

## Security notes

- Access and refresh tokens are delivered only as `httpOnly`, `Secure`, `SameSite=Lax` cookies; they never appear in a response body. The storefront proxies `/api/*` to this API, so for the browser these are first-party cookies (cross-site cookies are blocked by Safari/iOS).
- Refresh tokens are stored as SHA-256 hashes, rotated on every use, and reuse of a rotated token revokes every session of the account.
- Authentication endpoints are rate-limited per client IP. Behind the storefront's relay, the visitor's IP comes from a header the API only believes when it carries the shared `STOREFRONT_PROXY_SECRET`, so a client calling the API directly cannot choose its own rate-limit bucket.
- Row Level Security is enabled on every table so that Supabase's auto-generated Data API cannot read or write application data. Every migration that creates a table must also enable RLS on it.
- CORS is restricted to the configured frontend origins.
- After 5 consecutive wrong passwords an account is locked for 15 minutes. The lock is temporary on purpose, so nobody can lock a customer out permanently.
- Every failed login (unknown email, wrong password, locked account) returns the same message and takes the same time (a dummy password hash is verified for unknown emails), so the login form cannot be used to discover registered emails. A deactivated account is only reported after the correct password. Registration still answers 409 for a taken email: it signs the new customer in straight away (so a recruiter can try the store without opening an inbox), and a taken email can't pretend to do that.
- Every response carries `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, a `Content-Security-Policy` that forbids loading anything and being framed, `Referrer-Policy: no-referrer` and a restrictive `Permissions-Policy`; the `Server` header is removed. Outside Development, HTTPS responses also carry `Strict-Transport-Security` (1 year).
- Expired refresh tokens are deleted by a background job every 6 hours.
- Checkout requires a confirmed email address (see below). Confirmation links carry a random 256-bit token; only its SHA-256 hash is stored, it expires after 24 hours, and asking for a new link voids the old one.

## Email

Two emails, sent through [Brevo](https://www.brevo.com/)'s transactional API over HTTPS (Render's free instances block outbound SMTP, so not SMTP):

- **Email confirmation.** Registration signs the customer in at once and emails a link to `/account/confirm-email?token=...` on the storefront. Browsing and the bag work right away; checkout answers 403 until the link is opened. The link works in any browser (the token is the proof), stays valid for 24 hours, and `POST /auth/resend-confirmation` sends a new one. Accounts created before this feature were marked confirmed by the migration.
- **Order receipt.** Sent when the payment webhook marks an order paid, by the one notification that actually changed it, so Stripe's retries never send it twice.

Sending never fails the request that triggered it: a delivery error is logged and the customer can ask for the link again. Customer-typed values (names, address) are HTML-encoded in the templates. Locally, with no `Email:BrevoApiKey`, the emails (and their links) appear in the API's console output.

### Granting admin access

There is intentionally no API endpoint that grants elevated privileges. An operator promotes an existing account directly in the database (Supabase SQL editor):

```sql
UPDATE "Users" SET "Role" = 'Admin' WHERE "Email" = 'operator@example.com';
```

The new role takes effect at the account's next login or token refresh.

## Product images

Images are stored in a public Supabase Storage bucket named `product-images`. Each `ProductImages` row holds the object path inside that bucket (for example `products/rolex-submariner-date/01.jpg`), alternative text and a sort order; the image with the lowest sort order is the product's primary image. The seeded catalog expects three images per product, named `01.jpg`, `02.jpg` and `03.jpg` under `products/<product-slug>/`.

## Shopping bag

- Belongs to a signed-in customer, or to a visitor through a random token in an httpOnly `cart_token` cookie (only its SHA-256 is stored, like refresh tokens). On sign-in, registration and token refresh the guest bag is merged into the account's (quantities add up within the limits) and deleted.
- Prices are never stored in the bag: every answer is recomputed from today's prices, and every change answers with the whole bag.
- At most 10 of each piece and never more than the stock. A line whose stock fell afterwards is flagged (`isAvailable: false`) instead of being changed silently. Stock is checked, not reserved: reserving happens at checkout.
- Adding is rate-limited per IP (it creates guest bags), and guest bags idle for 30 days are deleted by the cleanup job.

## Checkout and orders

Payment runs on **Stripe Checkout** (test mode): Stripe hosts the payment page, so card details never reach this API.

```
POST /checkout ──► order PendingPayment, stock held ──► Stripe payment page
                                                          │
Stripe ──webhook──► checkout.session.completed ──► Paid, pieces leave the bag
                    checkout.session.expired   ──► Cancelled, stock returned
```

- **The API prices everything.** The order is built from the bag and today's prices; the browser never sends an amount. Name, size, SKU, price and the shipping address are copied into the order, so later catalog changes never alter a placed order. Shipping is free from $500, otherwise $25.
- **No overselling.** Stock is held with one conditional `UPDATE ... SET stock = stock - n WHERE stock >= n` per line (rows always locked in the same order, so two checkouts can't deadlock), inside the transaction that saves the order. A database check keeps stock from ever going below zero.
- **Webhook security.** Every call is verified against its `Stripe-Signature` (HMAC of the exact body with the webhook secret, under 5 minutes old) before anything is believed; the endpoint skips the CSRF origin check because it is server-to-server, and the amount paid must match the order.
- **Idempotent by design.** Status changes are conditional updates (`PendingPayment → Paid` only if still pending), so a repeated or late notification is a no-op and stock is never returned twice. Stripe requests carry an idempotency key per order.
- **Abandoned payments.** The payment page expires with the stock hold (35 minutes). Starting a new checkout closes the previous page and cancels its order; the cleanup job (every 15 minutes) cancels any unpaid order whose hold ran out, in case a notification never arrives.
- `GET /orders` lists paid orders only; `GET /orders/{id}` returns any of the customer's orders, which is how the confirmation page follows a payment until Stripe confirms it.

### Trying it locally

1. Create a free Stripe account (it starts in test mode) and copy the **secret key** (`sk_test_...`) from *Developers → API keys* into `Stripe:SecretKey`.
2. Install the [Stripe CLI](https://docs.stripe.com/stripe-cli), run `stripe login`, then keep this running while you test:
   ```bash
   stripe listen --events checkout.session.completed,checkout.session.expired,checkout.session.async_payment_succeeded,checkout.session.async_payment_failed --forward-to localhost:5152/api/v1/payments/stripe/webhook
   ```
   It prints a `whsec_...` secret: set it as `Stripe:WebhookSecret` and restart the API.
3. Check out from the storefront and pay with the test card `4242 4242 4242 4242` (any future date, any CVC).

In production, add a webhook endpoint in the Stripe dashboard pointing at `https://<api>/api/v1/payments/stripe/webhook` with the events `checkout.session.completed`, `checkout.session.expired`, `checkout.session.async_payment_succeeded` and `checkout.session.async_payment_failed`, and set its signing secret as `Stripe__WebhookSecret` on Render.

