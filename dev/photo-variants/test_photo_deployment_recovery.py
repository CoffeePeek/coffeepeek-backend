import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest

from test_photo_release import BASH, ROOT, SCRIPTS


@unittest.skipUnless(BASH, "Bash is required for deployment recovery tests")
class BackupScriptTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.deploy = self.root / "deploy"
        self.scripts = self.deploy / "scripts"
        self.scripts.mkdir(parents=True)
        self.bin = self.root / "bin"
        self.bin.mkdir()
        for script in ("backup-production.sh", "rehearse-restore.sh", "release-lock.sh"):
            shutil.copyfile(SCRIPTS / script, self.scripts / script)
        for name in ("docker-compose.yml", "Caddyfile"):
            (self.deploy / name).touch()
        for name in ("minio", "imgproxy", "postgres", "coffee-import"):
            (self.deploy / name).mkdir()
        (self.deploy / ".release-state").mkdir()
        (self.deploy / ".release-state" / "lock").touch()
        (self.deploy / ".env").write_text("IMAGE_TAG=dev\n", encoding="utf-8")
        password = self.root / "restic-password"
        password.touch()
        bootstrap = self.root / "bootstrap.sh"
        bootstrap.write_text('''if command -v cygpath >/dev/null 2>&1; then
  export PATH="$(cygpath -u "$TEST_BIN"):$PATH"
else
  export PATH="$TEST_BIN:$PATH"
fi
''', encoding="utf-8", newline="\n")
        self.log = self.root / "events"
        self.environment = os.environ | {
            "BASH_ENV": bootstrap.as_posix(), "TEST_BIN": self.bin.as_posix(),
            "TEST_LOG": self.log.as_posix(), "STATE_DIRECTORY": self.root.as_posix(),
            "TMPDIR": self.root.as_posix(), "RESTIC_REPOSITORY": "sftp:example.invalid:/test",
            "RESTIC_PASSWORD_FILE": password.as_posix(),
            "TEST_PYTHON": Path(sys.executable).as_posix(),
        }
        self.stub("python3", 'exec "$TEST_PYTHON" "$@"')
        if not shutil.which("flock"):
            self.stub("flock", "exit 0")
        self.stub("docker", '''case "$*" in
  "compose exec -T postgres sh -ec "*)
    echo "dump ${!#}" >> "$TEST_LOG"
    if [[ "${TEST_FAILURE:-}" == "${!#}" ]]; then exit 41; fi
    printf 'PGDMP'
    ;;
  "compose exec -T postgres pg_restore --list")
    test "$(cat)" = PGDMP
    ;;
  "compose ps -q minio") echo minio-container ;;
  "inspect --format "*) echo 'sha256:test-minio' ;;
  "compose run "*)
    [[ "$*" == *"--entrypoint /bin/sh minio-init"* ]]
    echo objects >> "$TEST_LOG"
    if [[ "${TEST_FAILURE:-}" == minio ]]; then exit 42; fi
    while [[ "$1" != --volume ]]; do shift; done
    target="${2%:/backup}"
    mkdir -p "$target"/coffeepeek.{shops,avatars,checkins,checkin-variants}
    printf zip > "$target/source-bucket-metadata.zip"
    ;;
  "run --rm -d --network none "*) echo scratch-postgres ;;
  "exec scratch-postgres pg_isready "*) exit 0 ;;
  "exec scratch-postgres createdb "*) echo "create ${!#}" >> "$TEST_LOG" ;;
  "exec -i scratch-postgres pg_restore "*)
    test "$(cat)" = PGDMP
    echo "restore ${!#}" >> "$TEST_LOG"
    ;;
  "exec scratch-postgres psql "*) echo "verify database" >> "$TEST_LOG" ;;
  "stop scratch-postgres") echo "stop scratch" >> "$TEST_LOG" ;;
  *) exit 43 ;;
esac''')
        self.stub("restic", '''case "$*" in
  "cat config") exit 0 ;;
  "backup --json --tag coffeepeek-production databases config objects image-tag")
    for database in cpaccountdb cpshopsdb cpmoderationdb cpmediadb; do
      test "$(cat "databases/$database.dump")" = PGDMP
    done
    test -s config/deploy/.env
    test -s objects/source-bucket-metadata.zip
    echo offsite >> "$TEST_LOG"
    printf '%s\n' '{"message_type":"summary","snapshot_id":"12345678"}'
    ;;
  "restore "*)
    [[ "$3" == --target && "$5" == --verify ]]
    target="$4"
    mkdir -p "$target/databases" "$target/config/deploy" "$target/objects"/coffeepeek.{shops,avatars,checkins,checkin-variants}
    for database in cpaccountdb cpshopsdb cpmoderationdb cpmediadb; do
      printf PGDMP > "$target/databases/$database.dump"
    done
    printf zip > "$target/objects/source-bucket-metadata.zip"
    printf dev > "$target/image-tag"
    printf env > "$target/config/deploy/.env"
    ;;
  *) exit 44 ;;
esac''')

    def stub(self, name, body):
        target = self.bin / name
        target.write_text("#!/usr/bin/env bash\nset -euo pipefail\n" + body + "\n", encoding="utf-8", newline="\n")
        target.chmod(0o755)

    def run_script(self, script, *args, **environment):
        return subprocess.run([BASH, (self.scripts / script).as_posix(), *args], cwd=self.root,
                              env=self.environment | environment, capture_output=True, text=True, timeout=30)

    def test_offsite_publish_follows_all_database_and_object_captures(self):
        result = self.run_script("backup-production.sh")
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertEqual(["dump cpaccountdb", "dump cpshopsdb", "dump cpmoderationdb",
                          "dump cpmediadb", "objects", "offsite"], self.log.read_text().splitlines())
        self.assertFalse(list(self.root.glob("coffeepeek-backup.*")))
        self.assertIn("Restore snapshot 12345678.", result.stdout)

    def test_capture_failure_does_not_publish_partial_snapshot(self):
        for failure in ("cpmoderationdb", "minio"):
            with self.subTest(failure=failure):
                result = self.run_script("backup-production.sh", TEST_FAILURE=failure)
                self.assertNotEqual(0, result.returncode)
                self.assertNotIn("offsite", self.log.read_text())
                self.assertFalse(list(self.root.glob("coffeepeek-backup.*")))

    def test_rehearsal_imports_each_database_and_cleans_up(self):
        result = self.run_script("rehearse-restore.sh", "a" * 8)
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        events = self.log.read_text().splitlines()
        self.assertEqual(4, events.count("verify database"))
        self.assertEqual("stop scratch", events[-1])
        self.assertFalse(list(self.root.glob("coffeepeek-restore.*")))


class SshWorkflowTests(unittest.TestCase):
    def test_both_workflows_require_the_pinned_key_for_each_ssh_command(self):
        for name, expected in (("ci-cd.yml", 2), ("photo-production-operations.yml", 4)):
            workflow = (ROOT / ".github" / "workflows" / name).read_text(encoding="utf-8")
            self.assertNotIn("ssh-keyscan", workflow)
            self.assertIn("VPS_SSH_KNOWN_HOSTS: ${{ secrets.VPS_SSH_KNOWN_HOSTS }}", workflow)
            self.assertEqual(expected, workflow.count("StrictHostKeyChecking=yes"))
            self.assertEqual(expected, workflow.count("GlobalKnownHostsFile=/dev/null"))
