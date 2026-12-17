# Loyalty: disposable checkout acceptance

This tests only synthetic users, a synthetic café and disposable PostgreSQL 17.
Do not use a production database, account, gateway or auth key.

## Run the automated check

Use the repository-pinned .NET SDK and a disposable PostgreSQL 17 instance.
For example, with local Docker:

```sh
docker run --rm --name cp-loyalty-test -p 127.0.0.1:56488:5432 \
  -e POSTGRES_HOST_AUTH_METHOD=trust postgres:17
```

In another terminal:

```sh
export COFFEEPEEK_LIVE_PG='Host=127.0.0.1;Port=56488;Database=postgres;Username=postgres'
export COFFEEPEEK_LIVE_PG_ALLOW_SUPERUSER=1  # only this disposable server
dotnet test CoffeePeek.Shops.Infrastructure.Tests -c Release \
  --filter 'FullyQualifiedName~StaffCheckoutThroughRealGatewayAndPostgres'
```

The test starts two real loopback Kestrel listeners. It uses the checked-in
YARP Loyalty path/policy, JWT validation and the production claims-to-headers
transform, Shops controllers and pre-generated Wolverine handlers. Only
ordinary-user token issuance and revocation-list membership are supplied by a
test allowlist; Account login, infrastructure deployment and POS are not involved.
The Shops live-test harness owns the ephemeral database and migrations.

Scenario: owner invites employee, employee accepts, member joins, member
issues a QR, employee reserves six paid lattes, identical retry keeps the
deadline, and a client transport drops the successful confirm reply.
The employee reads the known order and finds it committed. Confirming again
with the same key returns the same operations. A second basket spends the
issued coupon for one free drink and adds zero stamps. The ledger contains
one credit and one redemption, with no duplicate coupon issue. Anonymous
and unrelated users are rejected even with a spoofed staff header.

## Keep a local fixture open for manual API calls

```sh
export COFFEEPEEK_LOYALTY_FIXTURE_FILE="$(mktemp -d)/fixture.json"
dotnet test CoffeePeek.Shops.Infrastructure.Tests -c Release \
  --filter 'FullyQualifiedName~ManualLoyaltyApiFixtureSession'
```

The private JSON appears after migrations and seeding and is deleted on normal
exit. It contains a loopback URL, two short-lived local JWTs and synthetic
IDs. It is not a production credential. Do not copy it to a repo, public
tunnel or chat. The fixture stays up for ten minutes (or set
`COFFEEPEEK_LOYALTY_FIXTURE_SECONDS` to 5–600). It has no login or refresh
route and never binds a non-loopback address.

Use `memberJwt` for `POST /api/loyalty/presentations` (body: fresh UUID
`requestId`, `membershipId`, `purpose: "Accrual"`). Use `staffJwt` for
`POST /api/loyalty/work/orders/quotes`, with the returned token, point ID
and a line for six units of the fixture drink. Follow the [quote contract](loyalty-order-quotes.md)
and [decision contract](loyalty-order-decisions.md). After confirm, retrieve
`GET /api/loyalty/work/orders/{orderId}` before retrying an ambiguous response.
Use `GET /api/loyalty/me/wallet` as the member to obtain the newly issued
coupon ID, then create a fresh member presentation with `purpose: "Redeem"`
and the coupon ID. Reserve one unit with `selectedBenefit.kind: "ExistingCoupon"`.

## Android and iOS

Run the above test from Linux or macOS; it does not require an emulator or
Xcode. Mobile Sandbox is for UI scenarios, not this HTTP harness: the Android
Sandbox intentionally excludes the INTERNET permission. A separate local
debug client with an explicit endpoint and synthetic bearer injection would
be needed for network integration; normal login cannot target this fixture.
On the same host an Android emulator can use `adb reverse` for a loopback
debug endpoint; an iOS Simulator requires Xcode on a Mac. A physical iPhone
cannot reach another machine's loopback listener. Do not repoint TestFlight
or a Play build or expose this fixture to the Internet.
