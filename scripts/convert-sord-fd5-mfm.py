"""Decode HxC HXCMFM tracks to CHRN JSONL and export strict Sord FD-5 images."""

import argparse
import json
from pathlib import Path
import sys

from material_manifest import fingerprint, verify_artifact, write_artifact
from sord_fd5_mfm import decode_hxc, export_fd5


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    decode = commands.add_parser("decode", help="Decode a local HxC MFM container to JSONL")
    decode.add_argument("source", type=Path)
    decode.add_argument("workspace", type=Path)
    decode.add_argument("name")
    decode.add_argument("--kind", choices=("synthetic_fixture", "documented_reconstruction"), required=True)
    decode.add_argument("--source-url", default="unknown")
    decode.add_argument("--revision", default="unknown")
    decode.add_argument("--license", default="unknown")
    decode.add_argument("--check-cf5g", action="store_true", help="Require the documented CF-5/G reconstruction hashes")
    export = commands.add_parser("export", help="Export verified CHRN JSONL to a flat FD-5 image")
    export.add_argument("sidecar", type=Path, help="Manifest of the decoded JSONL")
    export.add_argument("workspace", type=Path)
    export.add_argument("name")
    export.add_argument("--heads", type=int, choices=(1, 2), required=True)
    args = parser.parse_args()
    try:
        if args.command == "decode":
            source = args.source.read_bytes()
            hashes = fingerprint(source)
            if args.check_cf5g and (
                args.kind != "documented_reconstruction" or
                (hashes["size"], hashes["crc32"], hashes["sha1"]) !=
                (500459, "766FF4BB", "46CD603ED9F65D979F30ABC61B8772F94A7C095A")
            ):
                raise ValueError("CF-5/G reconstruction size or checksum mismatch")
            records = decode_hxc(source)
            if any(not record["crc_ok"] for record in records):
                raise ValueError("ID or data CRC mismatch; no output written")
            data = "".join(json.dumps(record, sort_keys=True, separators=(",", ":")) + "\n"
                           for record in records).encode("utf-8")
            sidecar = write_artifact(args.workspace, args.name, data, kind=args.kind, device="Sord FD-5",
                                     revision=args.revision, source_url=args.source_url,
                                     source_sha256=hashes["sha256"], license=args.license,
                                     parameters={"container": "HXCMFM"},
                                     limitations=["Decoded track cells; no physical flux timing or filesystem validation."])
        else:
            manifest = verify_artifact(args.sidecar)
            if manifest["kind"] not in ("synthetic_fixture", "documented_reconstruction") or manifest["device"] != "Sord FD-5":
                raise ValueError("Expected a synthetic or reconstructed Sord FD-5 sector manifest")
            source = (args.sidecar.parent / manifest["output_file"]).read_bytes()
            if fingerprint(source)["sha256"] != manifest["output_sha256"]:
                raise ValueError("JSONL changed after verification")
            records = [json.loads(line) for line in source.decode("utf-8").splitlines()]
            data = export_fd5(records, args.heads)
            sidecar = write_artifact(args.workspace, args.name, data, kind=manifest["kind"], device="Sord FD-5",
                                     revision=manifest["revision"], source_url=manifest["source_url"],
                                     source_sha256=manifest["output_sha256"], license=manifest["license"],
                                     parameters={"heads": args.heads, "sector_order": "c,h,r"},
                                     limitations=["Geometry and CRC checked; filesystem and bootability not verified."])
        print(sidecar)
    except (OSError, ValueError, KeyError) as error:
        print(f"Error: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
