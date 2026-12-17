import importlib.util
import io
import os
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch

SCRIPTS = Path(__file__).resolve().parents[2] / "deploy" / "scripts"
sys.path.insert(0, str(SCRIPTS))
import attribution_production as operator

REVISION = "a" * 40
TOKEN = "phc_" + "local_test_only_" * 3


class ConfigurationTests(unittest.TestCase):
    def test_only_managed_values_change_and_quoted_decoy_is_preserved(self):
        original = b"IMAGE_TAG=sha-original\nPRIVATE='line\nPOSTHOG_HOST=inside-quote\n'\nPOSTHOG_HOST=https://old.example\nTAIL=preserved"
        result = operator.replace_values(original, {"POSTHOG_HOST": operator.HOST, "ATTRIBUTION_ANALYTICS_ENABLED": "true"})
        self.assertIn(b"PRIVATE='line\nPOSTHOG_HOST=inside-quote\n'", result)
        self.assertIn(b"TAIL=preserved\n", result)
        self.assertEqual(result.count(operator.HOST.encode()), 1)
        self.assertTrue(result.endswith(b"ATTRIBUTION_ANALYTICS_ENABLED=true\n"))

    def test_duplicate_managed_assignment_is_rejected(self):
        with self.assertRaises(ValueError):
            operator.replace_values(b"POSTHOG_HOST=a\nPOSTHOG_HOST=b\n", {"POSTHOG_HOST": operator.HOST})

    def test_executable_environment_is_rejected(self):
        with self.assertRaises(ValueError):
            operator.replace_values(b"PRIVATE=$(id)\n", {"ATTRIBUTION_DELIVERY_ENABLED": "false"})

    def test_multiline_managed_assignment_is_rejected(self):
        with self.assertRaises(ValueError):
            operator.replace_values(b"POSTHOG_HOST='a\nb'\n", {"POSTHOG_HOST": operator.HOST})

    def test_personal_token_and_unknown_host_or_key_are_rejected(self):
        for values in ({"POSTHOG_PROJECT_TOKEN": "phx_" + "x" * 30}, {"POSTHOG_HOST": "https://attacker.example"}, {"IMAGE_TAG": "anything"}):
            with self.assertRaises(ValueError):
                operator.replace_values(b"", values)

    def test_crlf_and_idempotent_update(self):
        values = {"ATTRIBUTION_ANALYTICS_ENABLED": "true", "POSTHOG_PROJECT_TOKEN": TOKEN}
        original = b"OTHER=value\r\nATTRIBUTION_ANALYTICS_ENABLED=false\r\n"
        result = operator.replace_values(original, values)
        self.assertEqual(result, operator.replace_values(result, values))
        self.assertNotIn(b"\n", result.replace(b"\r\n", b""))

    def test_atomic_write_rejects_non_file(self):
        with tempfile.TemporaryDirectory() as directory:
            with self.assertRaises(ValueError):
                operator.atomic_write(Path(directory), b"anything")


class CapabilitiesTests(unittest.TestCase):
    def test_default_empty_and_configured_gateway_ports_reach_the_published_gateway(self):
        for configured, expected in ((None, 8080), ("", 8080), ("15432", 15432)):
            with self.subTest(port=configured), patch.dict(os.environ, {}, clear=True), \
                 patch.object(operator.urllib.request, "urlopen") as urlopen:
                if configured is not None:
                    os.environ["GATEWAY_PORT"] = configured
                urlopen.return_value.__enter__.return_value = io.BytesIO(b'{"data":{"analyticsEnabled":true}}')
                self.assertTrue(operator.capabilities())
                urlopen.assert_called_once_with(
                    f"http://127.0.0.1:{expected}/api/v1/attribution/capabilities", timeout=10)

    def test_invalid_gateway_ports_are_rejected_before_network_access(self):
        for port in ("0", "65536", "-1", "8080/path", "example.com:80"):
            with self.subTest(port=port), patch.dict(os.environ, {"GATEWAY_PORT": port}), \
                 patch.object(operator.urllib.request, "urlopen") as urlopen:
                with self.assertRaises(ValueError):
                    operator.capabilities()
                urlopen.assert_not_called()


class RollbackTests(unittest.TestCase):
    def exercise(self, succeeds):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            original = b"IMAGE_TAG=preserved\nOTHER=preserved\n"
            (root / ".env").write_bytes(original)
            before = {"health": "healthy", "retention": True, "collection": False, "delivery": False}
            after = dict(before, collection=True, delivery=True, host=operator.HOST, tokenConfigured=True, tokenMatchesConfig=True)
            with patch.object(operator, "DEPLOY", root), patch.object(operator, "BACKUPS", root / "backups"), \
                 patch.object(operator, "inspect", side_effect=[before, after]), patch.object(operator, "restart") as restart, \
                 patch.object(operator, "capabilities", return_value=succeeds), patch.dict(os.environ, {}, clear=False):
                if succeeds:
                    result = operator.configure("enable", REVISION, {"projectId": 306763, "host": operator.HOST, "token": TOKEN})
                    self.assertFalse(result["readOnly"])
                    self.assertEqual(restart.call_count, 1)
                    self.assertIn(b"OTHER=preserved", (root / ".env").read_bytes())
                else:
                    previous = {key: os.environ.get(key) for key in operator.KEYS}
                    with self.assertRaises(RuntimeError):
                        operator.configure("enable", REVISION, {"projectId": 306763, "host": operator.HOST, "token": TOKEN})
                    self.assertEqual((root / ".env").read_bytes(), original)
                    self.assertEqual(restart.call_count, 2)
                    self.assertEqual({key: os.environ.get(key) for key in operator.KEYS}, previous)
                self.assertEqual(len(list((root / "backups").glob("*.env"))), 1)

    def test_enable_changes_only_attribution_and_restarts_only_once(self):
        self.exercise(True)

    def test_effective_configuration_failure_restores_file_and_process_environment(self):
        self.exercise(False)


if __name__ == "__main__":
    unittest.main()
