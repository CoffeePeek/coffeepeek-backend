import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest


ROOT = Path(__file__).resolve().parents[2]


@unittest.skipUnless(os.name == "posix", "Executes the production Bash lifecycle on Linux")
class HostLifecycleTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.deploy = self.root / "deploy"
        scripts = self.deploy / "scripts"
        scripts.mkdir(parents=True)
        for name in ("update.sh", "ci-deploy.sh", "stop-stack.sh", "release-lock.sh", "validate-storage-provider.py"):
            shutil.copyfile(ROOT / "deploy/scripts" / name, scripts / name)
        for name in ("ensure-secrets.sh", "check-coffee-import.sh", "prepare-wolverine-storage.sh"):
            (scripts / name).write_text("#!/bin/bash\nexit 0\n")
        (scripts / "prepare-images.sh").write_text("#!/bin/bash\nexit 99\n")
        (self.deploy / ".env").write_text("USE_HTTPS=0\nIMAGE_TAG=sha-" + "a" * 40 + "\n")
        commands = self.root / "commands"
        commands.mkdir()
        docker = commands / "docker"
        docker.write_text("""#!/usr/bin/env python3
import json, os, sys
with open(os.environ['DOCKER_COMMAND_LOG'], 'a') as f: f.write(json.dumps(sys.argv[1:]) + '\\n')
if 'config' in sys.argv and '--images' in sys.argv: print('example/app:sha-' + 'a' * 40)
if os.environ.get('MINIO_UNAVAILABLE') and any('minio' in x for x in sys.argv[1:]): sys.exit(71)
if os.environ.get('FAIL_APP_DRAIN') and 'stop' in sys.argv and 'shops' in sys.argv: sys.exit(7)
""")
        docker.chmod(0o755)
        curl = commands / "curl"
        curl.write_text("#!/bin/sh\nexit 0\n")
        curl.chmod(0o755)
        self.log = self.root / "docker.jsonl"
        self.env = os.environ | {"PATH": str(commands) + os.pathsep + os.environ["PATH"],
                                 "DOCKER_COMMAND_LOG": str(self.log)}
        self.env.pop("DEPLOY_IMAGE_TAG", None)

    def run_script(self, script, *args):
        return subprocess.run(["bash", str(self.deploy / "scripts" / script), *args],
                              env=self.env, capture_output=True, text=True, timeout=15)

    def calls(self):
        return [json.loads(x) for x in self.log.read_text().splitlines()] if self.log.exists() else []

    def test_shutdown_drains_applications_before_stopping_infrastructure(self):
        result = self.run_script("stop-stack.sh")
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertEqual([
            ["compose", "stop", "--timeout", "15", "gateway"],
            ["compose", "stop", "--timeout", "45", "shops", "moderation", "account", "media"],
            ["compose", "stop", "--timeout", "30"],
        ], self.calls())

    def test_failed_application_drain_does_not_stop_its_database(self):
        self.env["FAIL_APP_DRAIN"] = "1"
        result = self.run_script("stop-stack.sh")
        self.assertNotEqual(0, result.returncode)
        self.assertEqual(2, len(self.calls()))
        self.assertIn("shops", self.calls()[-1])

    def test_boot_uses_existing_images_and_waits_for_backends_before_gateway(self):
        result = self.run_script("update.sh", "--existing-images")
        self.assertEqual(0, result.returncode, result.stderr)
        calls = self.calls()
        self.assertTrue(any(x[:2] == ["image", "inspect"] for x in calls))
        self.assertFalse(any("pull" in x or "build" in x for x in calls))
        gateway = next(i for i, x in enumerate(calls) if "up" in x and x[-1] == "gateway")
        for service in ("account", "media", "shops", "moderation"):
            ready = next(i for i, x in enumerate(calls) if "exec" in x and service in x and "curl" in x)
            self.assertLess(ready, gateway)

    def configure_storage(self, provider):
        # Use the same complete offline role separation as the provider contract tests.
        from test_storage_provider import s3_environment
        values = {"USE_HTTPS": "0", "IMAGE_TAG": "sha-" + "a" * 40,
                  "POSTGRES_USER": "offline"}
        if provider == "s3":
            values.update(s3_environment())
        elif provider:
            values["STORAGE_PROVIDER"] = provider
        (self.deploy / ".env").write_text("".join(f"{key}={value}\n" for key, value in values.items()))

    def assert_local_storage_started(self, calls):
        self.assertTrue(any("up" in call and "minio" in call for call in calls))
        self.assertTrue(any("run" in call and "minio-init" in call for call in calls))

    def test_s3_boot_keeps_retained_minio_stopped_and_does_not_provision_it(self):
        self.configure_storage("s3")
        self.env["MINIO_UNAVAILABLE"] = "1"
        result = self.run_script("update.sh", "--existing-images")
        self.assertEqual(0, result.returncode, result.stderr)
        calls = self.calls()
        self.assertFalse(any("minio" in arg for call in calls for arg in call))
        self.assertTrue(any("up" in call and "gateway" in call for call in calls))
        self.assertTrue(all("--no-deps" in call for call in calls
                            if "up" in call and call[-1] in
                            ("checkin-renderer", "coffee-cutout", "account", "media", "shops", "moderation", "gateway", "imgproxy")))

    def test_s3_ci_deploy_needs_no_local_minio_and_keeps_it_stopped(self):
        self.configure_storage("s3")
        self.env.update(SKIP_MIGRATIONS="1", MINIO_UNAVAILABLE="1")
        (self.deploy / "scripts/prepare-images.sh").write_text("#!/bin/bash\nexit 0\n")
        result = self.run_script("ci-deploy.sh")
        self.assertEqual(0, result.returncode, result.stderr)
        calls = self.calls()
        self.assertFalse(any("minio" in arg for call in calls for arg in call))
        self.assertIn(["compose", "up", "-d", "--no-recreate", "postgres", "redis", "rabbitmq"], calls)
        self.assertFalse((self.deploy / ".release-state/pending").exists())

    def test_default_and_explicit_minio_boot_still_start_and_provision_storage(self):
        for provider in (None, "minio"):
            with self.subTest(provider=provider):
                self.configure_storage(provider)
                self.log.unlink(missing_ok=True)
                result = self.run_script("update.sh", "--existing-images")
                self.assertEqual(0, result.returncode, result.stderr)
                self.assert_local_storage_started(self.calls())

    def test_default_and_explicit_minio_ci_deploy_still_start_and_provision_storage(self):
        self.env["SKIP_MIGRATIONS"] = "1"
        (self.deploy / "scripts/prepare-images.sh").write_text("#!/bin/bash\nexit 0\n")
        for provider in (None, "minio"):
            with self.subTest(provider=provider):
                self.configure_storage(provider)
                self.log.unlink(missing_ok=True)
                result = self.run_script("ci-deploy.sh")
                self.assertEqual(0, result.returncode, result.stderr)
                calls = self.calls()
                self.assert_local_storage_started(calls)
                self.assertIn(["compose", "up", "-d", "--no-recreate", "postgres", "redis", "rabbitmq", "minio"], calls)

    def test_boot_refuses_an_unfinished_migration_release(self):
        state = self.deploy / ".release-state"
        state.mkdir()
        (state / "pending").write_text("sha-" + "b" * 40)
        result = self.run_script("update.sh", "--existing-images")
        self.assertNotEqual(0, result.returncode)
        self.assertIn("unfinished CI deployment", result.stderr)
        self.assertEqual([], self.calls())

    def test_boot_refuses_unverified_tags_and_overrides(self):
        for value, override in (("dev", None), ("sha-" + "a" * 40, "sha-" + "b" * 40)):
            (self.deploy / ".env").write_text("USE_HTTPS=0\nIMAGE_TAG=" + value + "\n")
            if override:
                self.env["DEPLOY_IMAGE_TAG"] = override
            result = self.run_script("update.sh", "--existing-images")
            self.assertNotEqual(0, result.returncode)
            self.assertIn("last verified immutable IMAGE_TAG", result.stderr)
            self.assertEqual([], self.calls())


if __name__ == "__main__":
    unittest.main()
