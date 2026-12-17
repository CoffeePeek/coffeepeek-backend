#!/usr/bin/env python3
"""Offline provider/coherence tests. Run with python3 -m unittest discover -s dev/deployment -p 'test_storage_provider.py'."""

import importlib.util
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest


ROOT = Path(__file__).resolve().parents[2]
SCRIPTS = ROOT / "deploy/scripts"
spec = importlib.util.spec_from_file_location("storage_provider", SCRIPTS / "validate-storage-provider.py")
provider = importlib.util.module_from_spec(spec)
spec.loader.exec_module(provider)


def s3_environment():
    env = {
        "STORAGE_PROVIDER": "s3",
        "S3_ENDPOINT": "https://storage-1512.s3hoster.by",
        "S3_UPLOAD_ENDPOINT": "https://storage-1512.s3hoster.by",
        "S3_PUBLIC_READ_ENDPOINT": "https://storage-1512.s3hoster.by",
        "S3_PUBLIC_HOST": "storage-1512.s3hoster.by",
        "S3_REGION": "us-east-1",
        "STORAGE_RENDERER_NETWORK": "storage-egress",
        "MINIO_PROVISION_ENABLED": "false",
    }
    for i, (access_name, secret_name) in enumerate((*provider.APP_ROLES, provider.BACKUP_ROLE)):
        env[access_name] = f"offline-role-{i}"
        env[secret_name] = f"offline-secret-{i}+/="
    return env


class StorageProviderTests(unittest.TestCase):
    def rejected(self, env):
        with self.assertRaises(provider.ConfigurationError):
            provider.validate(env)

    def test_existing_minio_and_disabled_provisioning_remain_valid(self):
        self.assertEqual("minio", provider.validate({}))
        self.assertEqual("minio", provider.validate({"STORAGE_PROVIDER": "minio", "MINIO_PROVISION_ENABLED": "false"}))

    def test_minio_write_gate_requires_matching_internal_origins(self):
        gate = {"MINIO_ENDPOINT": "http://minio-gate:9000", "MINIO_PROXY_UPSTREAM": "minio-gate:9000"}
        self.assertEqual("minio", provider.validate(gate))
        for env in ({"MINIO_ENDPOINT": gate["MINIO_ENDPOINT"]}, {"MINIO_PROXY_UPSTREAM": gate["MINIO_PROXY_UPSTREAM"]},
                    {"MINIO_ENDPOINT": "https://outside.example"}, {"MINIO_PROXY_UPSTREAM": "outside.example:443"}):
            with self.subTest(env=env):
                self.rejected(env)

    def test_unknown_provider_and_provision_flag_fail_closed(self):
        for env in ({"STORAGE_PROVIDER": "S3"}, {"STORAGE_PROVIDER": "other"}, {"MINIO_PROVISION_ENABLED": "0"}):
            self.rejected(env)

    def test_minio_rejects_every_nonempty_s3_setting(self):
        for name in (*provider.S3_SETTINGS, "S3_TYPO"):
            with self.subTest(name=name):
                self.rejected({"STORAGE_PROVIDER": "minio", name: "leftover-value"})
        self.assertEqual("minio", provider.validate({"S3_BACKUP_ACCESS_KEY": "", "S3_BACKUP_SECRET_KEY": ""}))

    def test_minio_rejects_renderer_egress(self):
        self.rejected({"STORAGE_RENDERER_NETWORK": "storage-egress"})

    def test_complete_s3_uses_four_app_roles_and_separate_backup(self):
        self.assertEqual("s3", provider.validate(s3_environment()))

    def test_s3_requires_every_endpoint_and_credential(self):
        env = s3_environment()
        for name in env:
            if name in ("STORAGE_PROVIDER", "MINIO_PROVISION_ENABLED", "STORAGE_RENDERER_NETWORK"):
                continue
            with self.subTest(name=name):
                changed = dict(env)
                del changed[name]
                self.rejected(changed)

    def test_s3_never_falls_back_to_minio_credentials(self):
        env = s3_environment()
        del env["S3_SECRET_KEY"]
        env.update(MINIO_ROOT_USER="old-root", MINIO_ROOT_PASSWORD="old-secret")
        self.rejected(env)

    def test_s3_rejects_shared_app_and_backup_identities(self):
        env = s3_environment()
        for name, _ in (*provider.APP_ROLES[1:], provider.BACKUP_ROLE):
            with self.subTest(name=name):
                self.rejected({**env, name: env["S3_ACCESS_KEY"]})

    def test_s3_origins_are_https_canonical_and_consistent(self):
        env = s3_environment()
        for value in ("http://storage-1512.s3hoster.by", "https://storage-1512.s3hoster.by/",
                      "https://name:secret@storage-1512.s3hoster.by", "https://storage-1512.s3hoster.by/path",
                      "https://storage-1512.s3hoster.by?query=1", "https://storage-1512.s3hoster.by#fragment",
                      "https://storage-1512.s3hoster.by:443", "https://storage-1512.s3hoster.by:bad"):
            with self.subTest(value=value):
                self.rejected({**env, "S3_ENDPOINT": value})
        for name in ("S3_UPLOAD_ENDPOINT", "S3_PUBLIC_READ_ENDPOINT"):
            self.rejected({**env, name: "https://other.example"})
        self.rejected({**env, "S3_PUBLIC_HOST": "other.example"})

    def test_s3_rejects_egress_or_rollback_configuration_drift(self):
        env = s3_environment()
        for changes in ({"STORAGE_RENDERER_NETWORK": "renderer-isolated"}, {"MINIO_PROVISION_ENABLED": "true"},
                        {"MINIO_PROVISION_ENABLED": ""}, {"MINIO_ENDPOINT": "http://minio-gate:9000"},
                        {"MINIO_PROXY_UPSTREAM": "minio-gate:9000"}, {"S3_UNKNOWN_OPTION": "value"}):
            self.rejected({**env, **changes})

    def test_s3_retains_existing_public_and_private_bucket_paths(self):
        for name, original in provider.BUCKETS.items():
            self.rejected({**s3_environment(), name: original + "-renamed"})

    def test_errors_do_not_disclose_credential_values(self):
        env = s3_environment()
        env["S3_VARIANT_READ_ACCESS_KEY"] = env["S3_ACCESS_KEY"]
        result = subprocess.run([sys.executable, str(SCRIPTS / "validate-storage-provider.py")],
                                env=env, capture_output=True, text=True, check=False)
        self.assertEqual(1, result.returncode)
        self.assertEqual("", result.stdout)
        for name, value in env.items():
            if "KEY" in name:
                self.assertNotIn(value, result.stderr)


class DeploymentGateTests(unittest.TestCase):
    def test_invalid_configuration_stops_both_entrypoints_before_env_or_docker_mutations(self):
        for script in ("update.sh", "ci-deploy.sh"):
            with self.subTest(script=script), tempfile.TemporaryDirectory() as tmp:
                deploy = Path(tmp)
                scripts = deploy / "scripts"
                scripts.mkdir()
                for name in (script, "validate-storage-provider.py"):
                    shutil.copyfile(SCRIPTS / name, scripts / name)
                # The only operation allowed before validation is acquiring the deployment lock.
                (scripts / "release-lock.sh").write_text("release_state=.release-state\nlock_release() { :; }\nrequire_no_pending_release() { :; }\n")
                (scripts / "ensure-secrets.sh").write_text('touch "env-mutated"\nexit 99\n')
                (deploy / ".env").write_text("STORAGE_PROVIDER=minio\nS3_ENDPOINT=https://wrong.example\n")
                result = subprocess.run(["bash", str(scripts / script)], env={"PATH": os.defpath},
                                        capture_output=True, text=True, check=False)
                self.assertEqual(1, result.returncode, result.stderr)
                self.assertIn("Storage configuration rejected", result.stderr)
                self.assertFalse((deploy / "env-mutated").exists())
                self.assertFalse((deploy / ".release-state").exists())

    def test_valid_configuration_reaches_secret_generation_in_both_entrypoints(self):
        for script in ("update.sh", "ci-deploy.sh"):
            with self.subTest(script=script), tempfile.TemporaryDirectory() as tmp:
                deploy = Path(tmp)
                scripts = deploy / "scripts"
                scripts.mkdir()
                for name in (script, "validate-storage-provider.py"):
                    shutil.copyfile(SCRIPTS / name, scripts / name)
                (scripts / "release-lock.sh").write_text("release_state=.release-state\nlock_release() { :; }\nrequire_no_pending_release() { :; }\n")
                (scripts / "ensure-secrets.sh").write_text('touch "env-mutated"\nexit 99\n')
                (deploy / ".env").write_text("STORAGE_PROVIDER=minio\n")
                result = subprocess.run(["bash", str(scripts / script)], env={"PATH": os.defpath},
                                        capture_output=True, text=True, check=False)
                self.assertEqual(99, result.returncode, result.stderr)
                self.assertTrue((deploy / "env-mutated").exists())

    def test_public_proxy_has_no_private_credentials_and_only_public_buckets(self):
        compose = (ROOT / "deploy/docker-compose.yml").read_text()
        public = compose.split("\n  imgproxy:\n", 1)[1].split("\n  checkin-renderer:\n", 1)[0]
        self.assertNotIn("AWS_", public)
        self.assertNotIn("S3_ACCESS_KEY", public)
        sources = next(line for line in public.splitlines() if "IMGPROXY_ALLOWED_SOURCES:" in line)
        self.assertIn("/${S3_SHOP_BUCKET:-coffeepeek.shops}/,", sources)
        self.assertIn("/${S3_AVATAR_BUCKET:-coffeepeek.avatars}/", sources)
        self.assertNotIn("checkins", sources)
        caddy = (ROOT / "deploy/Caddyfile").read_text()
        self.assertIn("header_up -Authorization", caddy)
        self.assertIn("header_up -Cookie", caddy)
        self.assertIn("reverse_proxy {$MINIO_PROXY_UPSTREAM:minio:9000}", caddy)


if __name__ == "__main__":
    unittest.main()
