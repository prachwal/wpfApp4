"""Initialize a local material workspace, copy verified files, or verify a sidecar."""

import argparse
import re
import sys

from material_manifest import AREAS, init_workspace, verified_copy, verify_artifact


def checksum(length):
    def parse(value):
        if not re.fullmatch(rf"[0-9a-fA-F]{{{length}}}", value):
            raise argparse.ArgumentTypeError(f"Expected {length} hexadecimal digits")
        return value.upper()
    return parse


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    init = commands.add_parser("init", help="Create the local workspace directories")
    init.add_argument("workspace")
    copy = commands.add_parser("copy", help="Copy a local file after checking its size and hashes")
    copy.add_argument("workspace")
    copy.add_argument("source")
    copy.add_argument("name", help="New filename in the directory for the selected kind")
    copy.add_argument("--kind", choices=AREAS, required=True)
    copy.add_argument("--device", required=True)
    copy.add_argument("--revision", default="unknown")
    copy.add_argument("--source-url", default="unknown")
    copy.add_argument("--license", default="unknown")
    copy.add_argument("--limitation", action="append", default=[])
    copy.add_argument("--size", type=int, required=True)
    copy.add_argument("--crc32", type=checksum(8), required=True)
    copy.add_argument("--sha1", type=checksum(40), required=True)
    verify = commands.add_parser("verify", help="Verify an artifact against its sidecar")
    verify.add_argument("sidecar")
    args = parser.parse_args()
    try:
        if args.command == "init":
            print(init_workspace(args.workspace))
        elif args.command == "copy":
            if args.size < 0:
                raise ValueError("Size must be nonnegative")
            print(verified_copy(args.source, args.workspace, args.name, size=args.size,
                                crc32=args.crc32, sha1=args.sha1, kind=args.kind, device=args.device,
                                revision=args.revision, source_url=args.source_url, license=args.license,
                                limitations=args.limitation))
        else:
            manifest = verify_artifact(args.sidecar)
            print(f"OK {manifest['output_file']} {manifest['output_sha256']}")
    except (OSError, ValueError, KeyError) as error:
        print(f"Error: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
