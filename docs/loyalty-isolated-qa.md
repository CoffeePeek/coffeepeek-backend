# Isolated device rehearsal for Loyalty
Run only from a developer checkout on the machine connected to the test device. Requires Docker Engine (local Unix context), OpenSSL and the repository .NET SDK.

```sh
bash dev/loyalty-qa-local.sh --isolated-local-fixture
```

The launcher creates a fresh PostgreSQL 17 container with an ephemeral loopback port and random password. The acceptance host migrates and seeds synthetic users, point and program. Both Gateway and Shops bind to loopback. The private fixture JSON contains a Gateway URL, synthetic IDs and short-lived tokens. It is not a distributable config, and there is no password login or refresh route. Do not copy its contents to chat, build artifacts, shared logs or any production environment. Exit to remove the container and fixture file; the test session lasts at most ten minutes.

Use the API scenario from [Loyalty local acceptance](loyalty-local-acceptance.md). For an Android client on the same host, use `adb reverse tcp:<gateway-port> tcp:<gateway-port>`; connect only with a developer build explicitly configured for loopback and local synthetic credentials. Normal release builds cannot target this fixture. Remove the port mapping after testing. Do not expose this fixture through a public tunnel nor distribute it as a long-running backend.

## Remote App Testers pilot prerequisites
Use an **existing private test host** only after its availability and network access have been confirmed. Provision a separate QA stack and empty PostgreSQL, separate login and revocation stores, independent JWT issuer/audience/secret and internal gateway secret, and isolated non-production storage. A trusted HTTPS hostname on the test VPN/private network must be reachable from the approved devices; do not make test listeners public. Use real Account registration/sign-in with allowlisted synthetic identities configured in QA, not fixture JWT injection. Seed a test-owned café/point, employee grant, member and published Loyalty program through the normal service boundaries. The Shops QA process needs `Loyalty__AccessEnabled`, `Loyalty__ProgramsEnabled`, `Loyalty__PresentationsEnabled`, and `Loyalty__OrdersEnabled` set to true; leave claims off unless explicitly testing campaigns. None of these settings goes into production.

Before App Testers upload, verify the installed Debug package targets only the QA origin, can sign in as approved test staff/member, denies unrelated actors, and handles quote, confirmation, lost-response readback, and cancellation. Build distribution alone is not server access control.
