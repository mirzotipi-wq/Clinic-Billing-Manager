"""Protect existing developer data by never rotating credentials during setup."""
import contextlib
import importlib.util
import io
import os
from pathlib import Path
import stat
import tempfile
import unittest
from unittest.mock import patch


ROOT = Path(__file__).resolve().parents[2]
SPEC = importlib.util.spec_from_file_location("setup_dev", ROOT / "tools" / "setup_dev.py")
setup_dev = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(setup_dev)


class DevelopmentSetupTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.addCleanup(self.temporary.cleanup)
        self.path = Path(self.temporary.name) / ".env"

    def test_first_setup_creates_distinct_private_credentials_and_second_setup_preserves_them(self):
        self.assertEqual(setup_dev.prepare_environment(self.path), list(setup_dev.PASSWORD_KEYS))
        first = self.path.read_bytes()
        values = dict(line.split("=", 1) for line in first.decode().splitlines())
        self.assertEqual(len(set(values.values())), 3)
        for value in values.values():
            self.assertGreaterEqual(len(value), 12)
            self.assertRegex(value, r"^Dev1_[a-f0-9]+$")
        if os.name == "posix":
            self.assertEqual(stat.S_IMODE(self.path.stat().st_mode), 0o600)
        self.assertEqual(setup_dev.prepare_environment(self.path), [])
        self.assertEqual(self.path.read_bytes(), first)

    def test_upgrade_keeps_existing_database_password_and_formatting_byte_for_byte(self):
        previous = b'# Existing local configuration\r\nexport CLINIC_SQL_PASSWORD = "existing SQL password"\r\nUNRELATED=value'
        self.path.write_bytes(previous)
        added = setup_dev.prepare_environment(self.path)
        self.assertEqual(added, list(setup_dev.PASSWORD_KEYS[1:]))
        result = self.path.read_bytes()
        self.assertTrue(result.startswith(previous + b"\n"))
        self.assertEqual(result.count(b"CLINIC_SQL_PASSWORD"), 1)

    def test_existing_staff_passwords_are_preserved_when_only_database_secret_is_missing(self):
        previous = b"CLINIC_RECEPTIONIST_PASSWORD='existing receptionist password'\nCLINIC_REVIEWER_PASSWORD=existing-reviewer-password\n"
        self.path.write_bytes(previous)
        self.assertEqual(setup_dev.prepare_environment(self.path), ["CLINIC_SQL_PASSWORD"])
        self.assertTrue(self.path.read_bytes().startswith(previous))

    def test_utf8_bom_does_not_hide_an_existing_database_password(self):
        previous = b"\xef\xbb\xbfCLINIC_SQL_PASSWORD=existing-password\n"
        self.path.write_bytes(previous)
        self.assertEqual(setup_dev.prepare_environment(self.path), list(setup_dev.PASSWORD_KEYS[1:]))
        self.assertTrue(self.path.read_bytes().startswith(previous))
        self.assertEqual(self.path.read_bytes().count(b"CLINIC_SQL_PASSWORD"), 1)

    def test_blank_or_duplicate_credentials_fail_without_rewriting_anything(self):
        for content in (b"CLINIC_SQL_PASSWORD=\n", b'CLINIC_SQL_PASSWORD=""\n',
                        b"CLINIC_SQL_PASSWORD=first\nCLINIC_SQL_PASSWORD=second\n"):
            with self.subTest(content=content):
                self.path.write_bytes(content)
                with self.assertRaises(ValueError):
                    setup_dev.prepare_environment(self.path)
                self.assertEqual(self.path.read_bytes(), content)
                self.assertFalse(self.path.with_name(".env.setup.lock").exists())

    def test_concurrent_setup_lock_prevents_a_second_credential_set(self):
        lock = self.path.with_name(".env.setup.lock")
        lock.write_text("")
        with self.assertRaisesRegex(ValueError, "Setup lock exists"):
            setup_dev.prepare_environment(self.path)
        self.assertFalse(self.path.exists())
        self.assertTrue(lock.exists())

    def test_command_output_does_not_print_generated_or_existing_secrets(self):
        self.path.write_text("CLINIC_SQL_PASSWORD=private-existing-password\n")
        output = io.StringIO()
        with patch("sys.argv", ["setup_dev.py", "--env-file", str(self.path)]), contextlib.redirect_stdout(output):
            self.assertEqual(setup_dev.main(), 0)
        text = output.getvalue()
        for line in self.path.read_text().splitlines():
            self.assertNotIn(line.split("=", 1)[1], text)
        self.assertIn("receptionist.demo", text)
        self.assertIn("reviewer.demo", text)


if __name__ == "__main__":
    unittest.main()
