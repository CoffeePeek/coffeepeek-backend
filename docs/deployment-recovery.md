# Production deployment and recovery

## Pin the VPS host key

Before merging the workflow change, use the VPS provider console or a previously verified SSH session to read the host public key from `/etc/ssh/ssh_host_ed25519_key.pub`. Add the complete `known_hosts` line to the GitHub Actions secret `VPS_SSH_KNOWN_HOSTS`. Use the exact hostname or IP stored in `VPS_HOST`, followed by the key type and public key. A key rotation requires updating the pin from the same trusted source. Both workflows stop if the pinned key is missing or the server presents a different key.

## Resume an interrupted deployment

CI writes `deploy/.release-state/pending` before changing infrastructure and appends phases and per-database migration results to `deploy/.release-state/journal`. `deploy/.env` keeps the last verified `IMAGE_TAG` until the candidate passes its HTTP checks. The journal survives repository sync. Releases, manual app updates, photo operations and backup capture share a VPS lock.

1. Read the journal and inspect `__EFMigrationsHistory` in the affected databases. A `started` record without `completed` means the result is uncertain. If the deployment connection dropped, wait for the `coffeepeek-ef-migrations` container to exit before retrying. For a migration with SQL outside the transaction, inspect the affected schema and data first.
2. For a transient failure, rerun the same CI deployment while its commit is still the desired release. EF uses each database's migration history on retry. For a forward fix on a newer commit, merge it to `main`, then manually dispatch **CI/CD** on `main` with `recover_failed_release` set to the exact tag in `pending`. The dispatch runs the normal build, tests and image publication before deploying.
3. Check all database completion records, the smoke results and the five running image revisions. A successful attempt promotes the new tag and clears `pending`. If the databases cannot be repaired forward, restore a verified snapshot into an isolated environment and validate schema compatibility and data loss before planning a production cutover.

If migrations fail, application writers stay stopped. The previously verified image tag is a reference for recovery. It may be incompatible with databases that already advanced. Review the migration state before restarting old binaries or restoring databases.

## PostgreSQL roles and first rollout

Run a normal migration-enabled release for the first deployment with service roles. `ensure-secrets.sh` fills eight independent passwords in the private `deploy/.env`. The existing `POSTGRES_USER` and password are reserved for PostgreSQL bootstrap and maintenance. Each application container receives only its own `cp_<service>_app` login. The `cp_<service>_migrator` login owns the service database and runs EF and Wolverine schema updates.

With writers stopped, the release provisions the roles and transfers existing CoffeePeek tables and routines in `public` and `wolverine` to the migrator. The release preserves existing rows and messages. It revokes default connections to other service databases, `postgres` and `template1`. Extension members stay under their existing owner. Review any site-specific grants before the rollout because the script changes default access through `PUBLIC`. [Provisioning SQL](../deploy/postgres/provision-service-roles.sql)

After EF migrations, each candidate image runs `db-apply` with its migrator login. The release checks the schema and access from the app login before starting writers. Image-only updates run those checks without applying schema changes. An interrupted release can repeat provisioning and schema checks. A rollback to compatible application images can retain the same service roles. When restoring logical dumps to a fresh cluster, run the migration-enabled release before starting application writers so the restored objects receive their owners and grants. [Wolverine storage step](../deploy/scripts/prepare-wolverine-storage.sh), [Wolverine storage commands](https://wolverinefx.net/guide/durability/managing)

## Run offsite backups

Install restic on the VPS and initialize a repository in a separate failure domain, such as another provider's S3-compatible bucket. Store the repository location, password-file path and backend credentials in root-readable `/etc/coffeepeek/backup.env` with mode 0600. Keep a recoverable copy of the password and read credentials outside the VPS. Use scoped credentials and configure retention and deletion protection on the backup side.

```text
RESTIC_REPOSITORY=s3:https://backup-provider.example/coffeepeek-backups
RESTIC_PASSWORD_FILE=/etc/coffeepeek/restic-password
```

After the first deployment has created `deploy/.release-state/lock` under the VPS deploy user, install `deploy/systemd/coffeepeek-backup.service` and `deploy/systemd/coffeepeek-backup.timer` under `/etc/systemd/system/`. Run `systemctl daemon-reload` and `systemctl start coffeepeek-backup.service`. Verify the run with `journalctl -u coffeepeek-backup.service` and confirm the new snapshot in the offsite repository. Then use `systemctl enable --now coffeepeek-backup.timer` to run it daily at 02:00 UTC.

The backup captures the four PostgreSQL databases, the current objects in all four provisioned MinIO buckets, bucket configuration including privacy policies, deployment configuration, and Android downloads when present. Budget temporary disk space for the complete capture. DB dumps and object copies run while application writers are active and have different capture times. For migrations that require a coordinated recovery point, plan a quiesced backup before the release. If object version history or custom object metadata is needed, retain it through MinIO replication or provider snapshots. Keep registry access and an offsite copy of the approved MinIO image so a fresh VPS can preload it. Production Compose uses the local MinIO image and accepts `MINIO_SERVER_IMAGE` for a preloaded verified digest. Keep RabbitMQ volume backups separately if recovery must retain messages that have already left the PostgreSQL outbox.

## Rehearse recovery

From an isolated Linux Docker host with read credentials for the backup repository, use the snapshot ID reported by a successful backup and run `bash deploy/scripts/rehearse-restore.sh SNAPSHOT_ID`. Restic can retain a partial snapshot on an upload that returns an error. The rehearsal verifies restored file contents and imports each database into a disposable PostgreSQL container. It checks that migration history is readable. For a full recovery rehearsal, import the saved bucket configuration and upload restored objects into an isolated MinIO instance. Check protected photo access through the Gateway and verify registration and login against the restored data. Record the snapshot date, observed data loss window and elapsed recovery time.

CI tests RabbitMQ 3.13, the same release series as production. Application deployment preserves the existing broker container. Plan the broker upgrade separately using a copy of the production broker data, verifying the existing node identity and feature flags and exercising Wolverine delivery before scheduling the change.
