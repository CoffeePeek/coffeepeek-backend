# VPS container lifecycle

The deployment workflow installs and activates `coffeepeek-stack.service` after
`ci-deploy.sh` exits and releases its lock. The unit remains active after its
startup command finishes. Its ordering after `docker.service` makes systemd run
its stop command before stopping Docker during a normal host shutdown.
The Docker dependency also starts the stack when Docker starts and propagates a
Docker daemon restart, so package upgrades do not leave the application stopped.

`stop-stack.sh` first removes gateway ingress, then drains all four application
services while PostgreSQL and RabbitMQ remain available. Infrastructure is
stopped only after that succeeds. Containers and volumes are retained. A forced
hypervisor power cut cannot be made graceful by the guest OS.

On boot, `update.sh --existing-images` uses the last verified immutable image tag
from `.env`, checks that images exist locally, starts dependencies, and waits for
each backend before starting the gateway. It does not pull images, run migrations,
or advance the verified tag. An unfinished release marker blocks application
startup until the normal release recovery procedure completes.

Manual installation after a successful release:

```sh
bash /opt/coffeepeek/deploy/scripts/install-stack-service.sh
systemctl is-active coffeepeek-stack.service
```

To remove the lifecycle unit without stopping a running application, disable it,
remove `/etc/systemd/system/coffeepeek-stack.service` and reload systemd. Do not use
`disable --now`: stopping this unit intentionally drains and stops the stack.
For image rollback, retain the unit and use the usual verified-release update
command; the next host boot uses whichever tag that successful update persisted.
