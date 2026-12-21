"""Local, deterministic provenance for generated or copied emulator materials."""

import hashlib
import json
from pathlib import Path
import re
import zlib

ROOT = Path(__file__).resolve().parents[1]
SCHEMA_VERSION = 1
GENERATOR_VERSION = "material-manifest/1"
AREAS = {
    "original_dump": "original",
    "documented_reconstruction": "reconstructed",
    "synthetic_fixture": "synthetic",
    "hardware_capture": "captures",
    "emulator_capture": "captures",
}
WORK_DIRS = (*dict.fromkeys(AREAS.values()), "reports")


def fingerprint(data):
    """Return the same checksums used by the local Sord/MTX inventory."""
    return {
        "size": len(data),
        "crc32": f"{zlib.crc32(data):08X}",
        "sha1": hashlib.sha1(data).hexdigest().upper(),
        "sha256": hashlib.sha256(data).hexdigest().upper(),
    }


def workspace_path(path):
    path = Path(path).resolve()
    if path == ROOT or path.is_relative_to(ROOT):
        raise ValueError("Workspace must be outside the repository")
    return path


def init_workspace(path):
    root = workspace_path(path)
    for name in WORK_DIRS:
        directory = root / name
        if not workspace_path(directory).is_relative_to(root):
            raise ValueError(f"Workspace directory escapes root: {name}")
        directory.mkdir(parents=True, exist_ok=True)
    return root


def artifact_path(root, kind, name):
    if kind not in AREAS:
        raise ValueError(f"Unknown material kind: {kind}")
    if not valid_name(name):
        raise ValueError("Artifact name must be a single filename")
    directory = root / AREAS[kind]
    if not directory.is_dir() or not workspace_path(directory).is_relative_to(root):
        raise ValueError("Initialize the workspace first")
    path = directory / name
    if not path.resolve().is_relative_to(directory.resolve()):
        raise ValueError("Artifact escapes its workspace directory")
    return path


def valid_name(name):
    return isinstance(name, str) and bool(name) and name not in (".", "..") and not any(
        char in name for char in ("/", "\\", ":")
    )


def validate_manifest(manifest):
    if not isinstance(manifest, dict) or manifest.get("schema_version") != SCHEMA_VERSION:
        raise ValueError("Unsupported manifest schema")
    strings = ("kind", "device", "revision", "source_url", "source_sha256", "output_file",
               "output_sha256", "generator_version", "license")
    if any(not isinstance(manifest.get(key), str) or not manifest[key] for key in strings):
        raise ValueError("Incomplete manifest")
    if manifest["kind"] not in AREAS or not valid_name(manifest["output_file"]):
        raise ValueError("Invalid material kind or filename")
    for key in ("source_sha256", "output_sha256"):
        value = manifest[key]
        if not (key == "source_sha256" and value == "unknown") and not re.fullmatch(r"[0-9A-Fa-f]{64}", value):
            raise ValueError(f"Invalid {key}")
    if not isinstance(manifest.get("parameters"), dict) or not isinstance(manifest.get("limitations"), list):
        raise ValueError("Invalid parameters or limitations")
    if not all(isinstance(item, str) for item in manifest["limitations"]):
        raise ValueError("Invalid limitations")
    if not isinstance(manifest.get("fingerprint"), dict):
        raise ValueError("Missing fingerprint")


def write_artifact(workspace, name, data, *, kind, device, revision="unknown",
                   source_url="unknown", source_sha256="unknown", parameters=None,
                   limitations=(), license="unknown", generator_version=GENERATOR_VERSION):
    """Create an artifact and its sidecar without replacing either existing file."""
    root = workspace_path(workspace)
    path = artifact_path(root, kind, name)
    sidecar = path.with_name(path.name + ".json")
    hashes = fingerprint(data)
    manifest = {
        "schema_version": SCHEMA_VERSION,
        "kind": kind,
        "device": device,
        "revision": revision,
        "source_url": source_url,
        "source_sha256": source_sha256,
        "output_file": name,
        "output_sha256": hashes["sha256"],
        "fingerprint": hashes,
        "generator_version": generator_version,
        "parameters": {} if parameters is None else parameters,
        "limitations": list(limitations) or ["unknown"],
        "license": license,
    }
    validate_manifest(manifest)
    encoded = (json.dumps(manifest, indent=2, ensure_ascii=False, sort_keys=True) + "\n").encode("utf-8")
    created = []
    try:
        with path.open("xb") as output:
            created.append(path)
            output.write(data)
        with sidecar.open("xb") as output:
            created.append(sidecar)
            output.write(encoded)
    except OSError:
        for item in reversed(created):
            item.unlink()
        raise
    return sidecar


def verified_copy(source, workspace, name, *, size, crc32, sha1, **metadata):
    data = Path(source).read_bytes()
    hashes = fingerprint(data)
    if (hashes["size"], hashes["crc32"], hashes["sha1"]) != (size, crc32.upper(), sha1.upper()):
        raise ValueError(f"Source size or checksum mismatch: {hashes}")
    return write_artifact(
        workspace, name, data, source_sha256=hashes["sha256"],
        parameters={"expected_size": size, "expected_crc32": crc32.upper(), "expected_sha1": sha1.upper()},
        **metadata,
    )


def verify_artifact(sidecar):
    sidecar = Path(sidecar)
    manifest = json.loads(sidecar.read_text(encoding="utf-8"))
    validate_manifest(manifest)
    name = manifest["output_file"]
    if sidecar.name != name + ".json":
        raise ValueError("Sidecar name does not match artifact")
    path = sidecar.parent / name
    if path.resolve().parent != sidecar.parent.resolve():
        raise ValueError("Artifact escapes manifest directory")
    hashes = fingerprint(path.read_bytes())
    if hashes != manifest["fingerprint"] or hashes["sha256"] != manifest["output_sha256"]:
        raise ValueError("Artifact checksum mismatch")
    return manifest
