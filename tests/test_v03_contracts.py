"""Phase 0 guard tests for `contracts/` v1 JSON schemas (Draft 2020-12), transport rules, and fixtures."""

from __future__ import annotations

import json
from pathlib import Path

import pytest
from jsonschema import Draft202012Validator

from capri.ui.avatar_ipc import AVATAR_IPC_MAX_LINE_BYTES, decode_avatar_ipc_line

REPO_ROOT = Path(__file__).resolve().parent.parent
CONTRACTS_DIR = REPO_ROOT / "contracts"
SCHEMAS_DIR = CONTRACTS_DIR / "schemas"
EXAMPLES_DIR = CONTRACTS_DIR / "examples"

EXPECTED_SDDL = "D:(A;;GA;;;OW)(A;;GA;;;BA)(A;;GA;;;SY)"


def _load_schema(name: str) -> dict:
    path = SCHEMAS_DIR / name
    assert path.is_file(), f"Missing contract schema: {path}"
    schema = json.loads(path.read_text(encoding="utf-8"))
    Draft202012Validator.check_schema(schema)
    return schema


def _load_jsonl(name: str) -> list[dict]:
    path = EXAMPLES_DIR / name
    assert path.is_file(), f"Missing contract fixture file: {path}"
    out = []
    for lineno, raw in enumerate(path.read_text(encoding="utf-8").splitlines(), start=1):
        line = raw.strip()
        if not line:
            continue
        obj = json.loads(line)
        assert isinstance(obj, dict), f"{name}:{lineno} must be a JSON object"
        out.append(obj)
    assert out, f"{name} must not be empty"
    return out


@pytest.mark.parametrize(
    ("schema_file", "expected_pipe", "expected_max_bytes"),
    [
        ("brain_ipc.v1.schema.json", r"\\.\pipe\capri-brain-<user>", 262144),
        ("avatar_ipc.v1.schema.json", r"\\.\pipe\capri-avatar-<user>", AVATAR_IPC_MAX_LINE_BYTES),
        ("desktop_ipc.v1.schema.json", r"\\.\pipe\capri-cyberdeck-<user>", 65536),
    ],
)
def test_v1_schemas_enforce_transport_security_and_timeouts(schema_file, expected_pipe, expected_max_bytes):
    schema = _load_schema(schema_file)
    assert schema["$schema"] == "https://json-schema.org/draft/2020-12/schema"
    tr = schema.get("x-capri-transport")
    assert isinstance(tr, dict)
    assert tr["pipe_template"] == expected_pipe
    assert tr["sddl"] == EXPECTED_SDDL
    assert tr["reject_remote_clients"] is True
    assert tr["fail_closed_acl"] is True
    assert tr["encoding"] == "utf-8-ndjson"
    assert tr["max_line_bytes"] == expected_max_bytes
    timeouts = tr["timeouts_ms"]
    for key in ("connect_ms", "request_ms", "stream_idle_ms", "heartbeat_ms", "shutdown_grace_ms"):
        assert isinstance(timeouts[key], int) and timeouts[key] > 0
    assert isinstance(tr["disconnect_policy"], str) and tr["disconnect_policy"]


def test_v1_contract_valid_and_invalid_fixtures_with_real_jsonschema():
    schemas = {
        "brain": _load_schema("brain_ipc.v1.schema.json"),
        "avatar": _load_schema("avatar_ipc.v1.schema.json"),
        "desktop": _load_schema("desktop_ipc.v1.schema.json"),
    }
    validators = {k: Draft202012Validator(v) for k, v in schemas.items()}

    for entry in _load_jsonl("valid_messages.jsonl"):
        ch = entry["channel"]
        payload = entry["payload"]
        max_bytes = int(schemas[ch]["x-capri-transport"]["max_line_bytes"])
        raw_line = (json.dumps(payload, ensure_ascii=False) + "\n").encode("utf-8")
        assert len(raw_line) <= max_bytes
        validators[ch].validate(payload)
        if ch == "avatar":
            decoded = decode_avatar_ipc_line(raw_line.strip())
            assert decoded is not None, f"Runtime avatar decoder rejected valid v1 fixture: {payload}"

    for entry in _load_jsonl("invalid_messages.jsonl"):
        ch = entry["channel"]
        payload = entry["payload"]
        assert not validators[ch].is_valid(payload), (
            f"Invalid fixture unexpectedly passed Draft 2020-12 schema ({ch}, {entry.get('reason')}): {payload}"
        )
        if ch == "avatar" and entry.get("reason") == "unsupported_version":
            assert decode_avatar_ipc_line(json.dumps(payload).encode("utf-8")) is None

    # Enforce line size limit across channels alongside Draft 2020-12 schema
    oversized = {"v": 1, "request_id": "req-big", "method": "ping", "params": {"blob": "x" * 300_000}}
    max_brain = int(schemas["brain"]["x-capri-transport"]["max_line_bytes"])
    assert len((json.dumps(oversized) + "\n").encode("utf-8")) > max_brain


def test_session_mutation_methods_schema_and_protocol():
    from capri.brain.protocol import validate_brain_request

    brain_validator = Draft202012Validator(_load_schema("brain_ipc.v1.schema.json"))

    valid_frames = [
        {"v": 1, "request_id": "r1", "method": "session.delete_turn", "params": {"session_id": "s1", "turn_id": "t1"}},
        {"v": 1, "request_id": "r2", "method": "session.rewind", "params": {"session_id": "s1", "turn_id": "t1"}},
        {"v": 1, "request_id": "r3", "method": "session.rewind", "params": {"session_id": "s1", "turn_id": "t1", "inclusive": False}},
        {"v": 1, "request_id": "r4", "method": "session.rename", "params": {"session_id": "s1", "title": "Focus Sprint"}},
    ]
    for frame in valid_frames:
        brain_validator.validate(frame)
        parsed, err = validate_brain_request((json.dumps(frame) + "\n").encode("utf-8"))
        assert err is None and parsed is not None

    invalid_frames = [
        {"v": 1, "request_id": "x1", "method": "session.delete_turn", "params": {"session_id": "s1"}},
        {"v": 1, "request_id": "x2", "method": "session.delete_turn", "params": {"session_id": "s1", "turn_id": "t1", "extra": 1}},
        {"v": 1, "request_id": "x3", "method": "session.rewind", "params": {"session_id": "s1", "turn_id": "t1", "inclusive": "yes"}},
        {"v": 1, "request_id": "x4", "method": "session.rewind", "params": {"session_id": "", "turn_id": "t1"}},
        {"v": 1, "request_id": "x5", "method": "session.rename", "params": {"session_id": "s1"}},
        {"v": 1, "request_id": "x6", "method": "session.rename", "params": {"session_id": "s1", "title": "ok", "extra": 1}},
        {"v": 1, "request_id": "x7", "method": "session.rename", "params": {"session_id": "s1", "title": "x" * 201}},
        {"v": 1, "request_id": "x8", "method": "session.rename", "params": {"session_id": "", "title": "ok"}},
        {"v": 1, "request_id": "x9", "method": "session.rename", "params": {"session_id": "s1", "title": ""}},
        {"v": 1, "request_id": "x10", "method": "session.rename", "params": {"session_id": "s1", "title": "   "}},
    ]
    for frame in invalid_frames:
        assert not brain_validator.is_valid(frame)
        parsed, err = validate_brain_request((json.dumps(frame) + "\n").encode("utf-8"))
        assert parsed is None and err is not None


def test_brain_schema_and_protocol_method_sets_stay_in_sync():
    from capri.brain.protocol import _EMPTY_PARAM_METHODS, VALID_BRAIN_METHODS, validate_brain_request

    schema = _load_schema("brain_ipc.v1.schema.json")
    brain_validator = Draft202012Validator(schema)

    req_def = schema["$defs"]["Request"]
    schema_methods = set(req_def["properties"]["method"]["enum"])
    assert schema_methods == set(VALID_BRAIN_METHODS)

    empty_rule = req_def["allOf"][0]
    schema_empty_methods = set(empty_rule["if"]["properties"]["method"]["enum"])
    assert schema_empty_methods == set(_EMPTY_PARAM_METHODS)

    for method in sorted(_EMPTY_PARAM_METHODS):
        ok_frame = {"v": 1, "request_id": f"ok-{method}", "method": method, "params": {}}
        brain_validator.validate(ok_frame)
        parsed, err = validate_brain_request((json.dumps(ok_frame) + "\n").encode("utf-8"))
        assert err is None and parsed is not None

        bad_frame = {"v": 1, "request_id": f"bad-{method}", "method": method, "params": {"unexpected": 1}}
        assert not brain_validator.is_valid(bad_frame), f"Schema allowed params on empty-param method {method}"
        parsed_bad, err_bad = validate_brain_request((json.dumps(bad_frame) + "\n").encode("utf-8"))
        assert parsed_bad is None and err_bad is not None
