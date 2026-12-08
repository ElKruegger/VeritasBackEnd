# CLAUDE.md — Véritas backend

Context for AI coding agents (and humans) working on this repository. Read this first.

## Product
Véritas is a portfolio-grade luxury menswear and lifestyle e-commerce platform (tailoring, footwear, watches, accessories, fragrances), with an editorial aesthetic comparable to Mr Porter. All code, commits, docs, API messages and seed copy are in **English**. Single currency (USD), no i18n.

Stack: ASP.NET Core Web API on .NET 10 (this repo) · Next.js 16 + TypeScript + Tailwind storefront (separate repo, VeritasFrontEnd) · PostgreSQL on Supabase · Supabase Storage for product images · Stripe Checkout (test mode) · Brevo transactional email over HTTPS (Render's free tier blocks SMTP) · Docker image deployed to Render · frontend on Vercel · GitHub Actions for CI/CD.

## Current state
Done: catalog (brands, categories, products, variants, images) with filters, size/in-stock filter, sorting, filter facets, related products and paging · auth (register, login, refresh-token rotation with reuse detection, logout, me) in httpOnly `SameSite=Lax` cookies, used by the storefront through its `/api/*` proxy · roles (`Customer`/`Admin`) with an `AdminOnly` policy on every catalog write · FluentValidation · CORS · CSRF origin validation · rate limiting on auth (per visitor IP, relayed by the storefront with a shared secret) · Serilog · RLS on every table · idempotent demo seed (27 products) · security headers + HSTS · account lockout (5 failures → 15 min) · login user-enumeration hardening · background cleanup (expired refresh tokens, idle guest bags, unpaid orders whose stock hold ran out) · exact OpenAPI contract (strict numbers, enums by name, non-nullable properties required) consumed by the storefront's generated types · shopping bag (guest bag in an httpOnly cookie, merged on sign-in, totals recomputed by the API) · address book · checkout with Stripe Checkout (stock held by conditional UPDATEs, signature-verified idempotent webhook, order snapshot, flat shipping rule) · order history · email confirmation (checkout waits for it; hashed 24 h link tokens) and order receipts through Brevo (`IEmailService`) · 245 unit tests · 63 security integration tests (WebApplicationFactory + Testcontainers PostgreSQL) · CI workflow · Dockerfile + docker-compose · CD workflow (GHCR image → `--migrate` on Supabase → Render deploy hook), proven on main.

Deployed: Render service `veritas-api` (https://veritas-api-kr8z.onrender.com), deployed by the CD workflow's hook; Stripe (test mode) webhook configured in production. Changing Render environment variables needs "Save and deploy" (or a manual restart) to take effect. `Keep API warm` pings the deployed API every 10 minutes once `API_PUBLIC_URL` is set.

Roadmap, in order:
1. Brevo in production: set `Email__BrevoApiKey` and `Email__FromAddress` on Render (until then emails are only logged as not sent).
2. Password reset via email (reuses `IEmailService` and the hashed link-token pattern).
3. Later: Redis (HybridCache for the catalog, idempotency keys), RabbitMQ with the Outbox pattern and a Node.js worker for order emails.
Open security backlog: least-privilege DB role (the API connects as `postgres`), registration still answers 409 for a taken email (it signs in immediately, by design, so a taken email can't look identical).

## Layout (Clean Architecture — dependencies point inwards only)
- `LuxuryStore.Domain` — entities (`BaseEntity` gives Id/CreatedAt/UpdatedAt), enums. No packages.
- `LuxuryStore.Application` — DTOs, `I*Service`/`I*Repository`/`IUnitOfWork` interfaces, services, `MappingExtensions` (hand-written, no AutoMapper), `Validation/` (FluentValidation). Never references Infrastructure or EF Core.
- `LuxuryStore.Infrastructure` — `AppDbContext`, `Persistence/Configurations` (one `IEntityTypeConfiguration<T>` per entity), `Migrations/`, repositories + `UnitOfWork`, `Security/TokenService`, `Storage/ImageUrlResolver`, `Persistence/Seed/CatalogSeeder`.
- `LuxuryStore-Backend` — controllers (thin, no try/catch), `Program.cs`, `Middleware/GlobalExceptionHandler`, `Middleware/OriginValidationMiddleware` (CSRF), `Filters/FluentValidationFilter`, `Authorization/Policies`, `Contract/` (JSON rules and OpenAPI transformers).
- `LuxuryStore.UnitTests` — xUnit v3 + NSubstitute + Shouldly; folders mirror the layer under test. No database, no network.
- `LuxuryStore.IntegrationTests` — the whole API (`WebApplicationFactory<Program>`, environment `Testing`, no user-secrets) against a Testcontainers PostgreSQL; needs Docker. `Infrastructure/VeritasApiFactory` is one assembly fixture for the run (Serilog's bootstrap logger can only be frozen once per process); `Visitor` is one browser (own cookies, own IP relayed with the storefront proxy secret so rate limits don't collide); `FakePaymentGateway` replaces Stripe but keeps the real webhook signature check. `Security/` holds the attacker tests.

## Commands (repo root)
```
dotnet build LuxuryStore-Backend.slnx
dotnet test                                                          # Microsoft.Testing.Platform via global.json (integration tests need Docker running)
dotnet test --project LuxuryStore.UnitTests                          # unit tests only, no Docker
dotnet run --project LuxuryStore-Backend --launch-profile https      # https://localhost:7214, Scalar at /scalar
dotnet run --project LuxuryStore-Backend -- --migrate --seed         # one-shot: apply migrations, load demo catalog, exit
dotnet ef migrations add <Name> --project LuxuryStore.Infrastructure --startup-project LuxuryStore-Backend
dotnet ef migrations list      --project LuxuryStore.Infrastructure --startup-project LuxuryStore-Backend
```
Docker (local API + throwaway PostgreSQL, isolated from Supabase):
```
docker compose up -d db
docker compose run --rm api --migrate --seed
docker compose up -d --build api          # http://localhost:8080/scalar
docker compose logs -f api
docker compose down                       # add -v to delete the database volume
```
Local secrets live in user-secrets of `LuxuryStore-Backend/`: `ConnectionStrings:DefaultConnection`, `Jwt:SigningKey` (>= 32 bytes). Never read, print or commit them. Local development uses the Docker PostgreSQL (`docker compose up -d db`, port 5433), never the Supabase production database: production schema changes only through the CD pipeline.

## Definition of done
A change is finished only when `dotnet build LuxuryStore-Backend.slnx` has 0 errors and `dotnet test` passes. Say which commands you ran and their result. If a change affects the Docker image or `Program.cs` startup, also run the docker compose steps above.

## Conventions — follow these
- **Every migration that creates a table must also run `ALTER TABLE public."<Table>" ENABLE ROW LEVEL SECURITY;`** (Supabase exposes `public` through its Data API).
- Review every scaffolded migration: new NOT NULL columns get a meaningful `defaultValue` (EF scaffolds `""`), and data must be copied before a column is dropped.
- Migrations never run on normal startup; they run through the one-shot `--migrate` mode (the CD pipeline runs the same image with it).
- Never expose entities from controllers — DTOs only. Map in `MappingExtensions`.
- Validation lives in `Application/Validation` as `AbstractValidator<TDto>`; no DataAnnotations on DTOs. Max lengths must match the EF configuration.
- Services throw `NotFoundException` / `ConflictException` / `UnauthorizedException`; `GlobalExceptionHandler` maps them to 404/409/401 Problem Details.
- Repositories read with `AsNoTracking()`; services call `IUnitOfWork.SaveChangesAsync()` once per operation. Never `Include()` a navigation on an entity that is then passed to `Update()` (EF marks the whole graph Modified).
- Catalog writes use `[Authorize(Policy = Policies.AdminOnly)]`. Roles come from `Users.Role` (text). No endpoint grants Admin.
- Auth cookies are written/cleared only through `Controllers/AuthCookies.cs`, the guest bag cookie only through `Controllers/CartCookies.cs` (options must match for deletion to work).
- Bag quantity rules live in `Application/Common/CartRules.cs` (pure functions, tested on their own); `CartService` applies them. Checkout rules (shipping, reservation lifetime, order numbers, shipping countries) live in `Application/Common/CheckoutRules.cs`; the storefront mirrors the country list.
- Stripe is only ever reached through `IPaymentGateway` (Infrastructure/Payments/StripePaymentGateway); Application code never references the Stripe SDK. Order status changes and stock moves go through the conditional repository methods (`TryMarkPaidAsync`, `TryCancelAsync`, `TryTakeStockAsync`), never through a read-modify-write.
- JWT uses short claim names (`sub`, `email`, `role`, `given_name`, `family_name`) with `MapInboundClaims = false`.
- State-changing endpoints are protected by `OriginValidationMiddleware`; a webhook that must accept cross-site posts uses `[SkipOriginValidation]` and verifies its own signature.
- Images: `ProductImages.Path` is a bucket object path or absolute https URL; `IImageUrlResolver` produces the public URL. Lowest `SortOrder` = primary image.
- The OpenAPI document is the storefront's contract: the frontend generates its TypeScript types from it. Renaming or removing a DTO property, or making one nullable, is a breaking change for the frontend. JSON rules live in `Contract/ApiJson.cs` and apply to both serializer option sets (controllers and OpenAPI) — never configure one without the other.
- Prices: `numeric(10,2)`, USD only. Server always recalculates totals — never trust client prices.
- Package versions: shared `Microsoft.Extensions.*` floors are floating (`[10.0.12,)`) to avoid NU1605 downgrade errors. `System.Security.Cryptography.Xml`/`Pkcs` are pinned to `[10.0.13,)` for security fixes.
- A new endpoint is either protected or added on purpose to `PublicEndpoints` in `IntegrationTests/Security/EndpointAccessTests.cs`; a new security rule gets an integration test in `Security/` that checks the database, not only the status code. Integration tests never share accounts: each creates its own with `api.NewVisitor().SignUpAsync()` (which also opens the confirmation link from `api.Emails`; pass `confirmEmail: false` to test an unconfirmed customer).
- Emails go only through `IEmailService` (Application says what to send; `Infrastructure/Email/EmailService` writes it, `IEmailTransport` delivers it). Sending never throws to the caller. Every customer-typed value in a template goes through `Encode`. Tokens that go in links follow the email-confirmation pattern: `ITokenService.GenerateLinkToken()`, store only `HashToken`, give them an expiry.
- Every new business rule or bug fix comes with a unit test. Tests are named as sentences (`Reusing_an_already_rotated_token_revokes_every_session_of_the_user`) and pass `TestHelpers.Ct` to async calls.
- Do not add VSTest-only packages (`Microsoft.NET.Test.Sdk`, `xunit.runner.visualstudio`, `coverlet.collector`) — VSTest is not supported for xUnit v3 on the .NET 10 SDK.
- CI (`.github/workflows/ci.yml`) must stay green: build, tests, and the NuGet vulnerability audit (fails on High/Critical). XML comments in `.csproj` files must not contain `--`.
- Dockerfile, `.dockerignore` and YAML files keep LF line endings (`.gitattributes`).

## Git flow
One feature branch per topic → pull request into `developer` (CI must pass) → `developer` into `main` when stable → `main` deploys. The repository owner makes all commits and pushes: propose a commit message (Conventional Commits, English), never commit or push on your own.
