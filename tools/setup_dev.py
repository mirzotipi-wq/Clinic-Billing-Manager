"""Create missing local demo credentials without replacing existing values."""
import argparse
import os
from pathlib import Path
import re
import secrets
import stat
import sys


PASSWORD_KEYS = (
    "CLINIC_SQL_PASSWORD",
    "CLINIC_RECEPTIONIST_PASSWORD",
    "CLINIC_REVIEWER_PASSWORD",
)
ASSIGNMENT = re.compile(r"^\s*(?:export\s+)?([A-Za-z_][A-Za-z0-9_]*)\s*=(.*)$")


def prepare_environment(path: Path) -> list[str]:
    """Append only missing assignments; return key names, never secret values."""
    path = Path(path)
    lock = path.with_name(path.name + ".setup.lock")
    try:
        lock_fd = os.open(lock, os.O_WRONLY | os.O_CREAT | os.O_EXCL, 0o600)
    except FileExistsError as error:
        raise ValueError(f"Setup lock exists at {lock}; wait for the other setup process to finish.") from error
    try:
        os.close(lock_fd)
        if path.is_symlink() or (path.exists() and not path.is_file()):
            raise ValueError("The environment path must be a regular file, not a symlink.")
        original = path.read_bytes() if path.exists() else b""
        existing = set()
        for line in original.decode("utf-8-sig").splitlines():
            match = ASSIGNMENT.match(line)
            if not match or match[1] not in PASSWORD_KEYS:
                continue
            key, value = match[1], match[2].strip()
            if key in existing:
                raise ValueError(f"{key} is declared more than once; resolve the duplicate without changing the stored password.")
            if value in ("", "''", '""') or value.startswith("#"):
                raise ValueError(f"{key} is empty; restore or explicitly configure its password before running setup.")
            existing.add(key)

        missing = [key for key in PASSWORD_KEYS if key not in existing]
        additions = "".join(f"{key}=Dev1_{secrets.token_hex(24)}\n" for key in missing)
        if additions and original and not original.endswith(b"\n"):
            additions = "\n" + additions
        flags = os.O_WRONLY | os.O_CREAT | os.O_APPEND | getattr(os, "O_NOFOLLOW", 0)
        descriptor = os.open(path, flags, 0o600)
        with os.fdopen(descriptor, "ab") as output:
            if not stat.S_ISREG(os.fstat(output.fileno()).st_mode):
                raise ValueError("The environment path must be a regular file.")
            if hasattr(os, "fchmod"):
                os.fchmod(output.fileno(), 0o600)
            output.write(additions.encode("utf-8"))
            output.flush()
            os.fsync(output.fileno())
        return missing
    finally:
        lock.unlink()


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--env-file", type=Path,
                        default=Path(__file__).resolve().parents[1] / ".env",
                        help="local environment file (default: repository .env)")
    args = parser.parse_args()
    try:
        added = prepare_environment(args.env_file)
    except (OSError, UnicodeError, ValueError) as error:
        print(f"Setup did not complete: {error}", file=sys.stderr)
        return 1
    print(f"Prepared {args.env_file}; added {len(added)} missing credential(s). Existing values were preserved.")
    print("Read that ignored file locally for the staff passwords. Credentials are not printed.")
    print("Receptionist: receptionist.demo (CLINIC_RECEPTIONIST_PASSWORD)")
    print("Reviewer: reviewer.demo (CLINIC_REVIEWER_PASSWORD)")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
