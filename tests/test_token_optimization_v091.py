"""Tests for v0.9.1 token optimization (stale tool compaction & compact tool schemas)."""

from __future__ import annotations

from capri.core.agent import CapriAgent, _compact_tool_schema
from capri.core.config import AppConfig


def test_prepare_messages_compacts_stale_tool_outputs_but_keeps_active_turn_full():
    agent = CapriAgent.__new__(CapriAgent)
    agent.config = AppConfig()

    huge_old = '<web_page_content untrusted="true">\n' + ("A" * 4000) + "\n</web_page_content>"
    huge_active = "B" * 3500

    msgs = [
        {"role": "system", "content": "sys"},
        {"role": "user", "content": "read page"},
        {"role": "tool", "name": "fetch_web_page", "content": huge_old},
        {"role": "assistant", "content": "done"},
        {"role": "user", "content": "now read local file"},
        {"role": "tool", "name": "read_file", "content": huge_active},
    ]

    prepared = agent._prepare_messages_for_llm(msgs, provider="gemini")
    # Older turn tool output is compacted while preserving balanced untrusted tags (no duplicates, properly closed)
    assert len(prepared[2]["content"]) < 700
    assert prepared[2]["content"].count('<web_page_content untrusted="true">') == 1
    assert prepared[2]["content"].endswith("</web_page_content>")
    assert "compacted" in prepared[2]["content"]
    # Active turn tool output stays 100% intact
    assert prepared[5]["content"] == huge_active


def test_compact_tool_schema_trims_verbose_descriptions():
    verbose = {
        "type": "function",
        "function": {
            "name": "sample_tool",
            "description": "Short summary. " + ("Very long extra explanation. " * 20),
            "parameters": {
                "type": "object",
                "properties": {
                    "path": {"type": "string", "description": "Long parameter description that wastes tokens"},
                },
                "required": ["path"],
            },
        },
    }
    compact = _compact_tool_schema(verbose)
    assert compact["function"]["name"] == "sample_tool"
    assert len(compact["function"]["description"]) <= 80
    assert "description" not in compact["function"]["parameters"]["properties"]["path"]
