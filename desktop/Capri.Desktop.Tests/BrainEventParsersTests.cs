using System.Text.Json;
using Capri.Desktop.Core.Ipc;
using Xunit;

namespace Capri.Desktop.Tests;

public sealed class BrainEventParsersTests
{
    [Fact]
    public void ParseApprovalRequest_Reads_Brain_ToolName_And_Arguments()
    {
        using var doc = JsonDocument.Parse("""
        {
          "approval_id": "apr-123",
          "tool_name": "run_shell",
          "arguments": {
            "command": "Write-Output 'hello'",
            "timeout": 15
          },
          "risk": "ask",
          "summary": "Run shell command",
          "reason": "Policy mode ASK requires explicit user approval"
        }
        """);

        var model = BrainEventParsers.ParseApprovalRequest(doc.RootElement);

        Assert.Equal("apr-123", model.ApprovalId);
        Assert.Equal("run_shell", model.ToolName);
        Assert.Equal("ask", model.Risk);
        Assert.Equal("Run shell command", model.Summary);
        Assert.Equal("Policy mode ASK requires explicit user approval", model.Reason);
        Assert.Contains("Write-Output 'hello'", model.PrettyArgumentsJson);
        Assert.Contains("\"command\"", model.PrettyArgumentsJson);
    }

    [Fact]
    public void ParseSessionTurns_Reads_Brain_Turns_And_Tools()
    {
        using var doc = JsonDocument.Parse("""
        {
          "session": { "id": "sess-1", "title": "Diagnostics" },
          "turns": [
            {
              "id": "turn-1",
              "session_id": "sess-1",
              "sequence": 1,
              "user_text": "Check status",
              "tools": [
                { "name": "run_shell", "args": "{\"command\":\"hostname\"}", "result": "WORKSTATION" }
              ],
              "assistant_text": "Host is WORKSTATION.",
              "status": "completed"
            }
          ]
        }
        """);

        var entries = BrainEventParsers.ParseSessionTurns(doc.RootElement);

        Assert.Equal(3, entries.Count);
        Assert.Equal("You", entries[0].Role);
        Assert.Equal("Check status", entries[0].Text);
        Assert.Equal("turn-1", entries[0].TurnId);
        Assert.Equal(1, entries[0].Sequence);
        Assert.Equal("Tool", entries[1].Role);
        Assert.Contains("run_shell", entries[1].Text);
        Assert.Contains("WORKSTATION", entries[1].Text);
        Assert.Equal("turn-1", entries[1].TurnId);
        Assert.Equal(1, entries[1].Sequence);
        Assert.Equal("Capri", entries[2].Role);
        Assert.Equal("Host is WORKSTATION.", entries[2].Text);
        Assert.Equal("turn-1", entries[2].TurnId);
        Assert.Equal(1, entries[2].Sequence);
    }

    [Fact]
    public void ParseToolCallEvent_Reads_Phase_MetadataName_And_Data()
    {
        using var startDoc = JsonDocument.Parse("""
        {
          "phase": "tool_start",
          "data": "Запуск: web_search",
          "metadata": { "name": "web_search", "args": "{\"query\":\"capri\"}" }
        }
        """);
        var started = BrainEventParsers.ParseToolCallEvent(startDoc.RootElement);
        Assert.Equal("tool_start", started.Phase);
        Assert.Equal("web_search", started.ToolName);
        Assert.Contains("web_search", started.DisplayText);
        Assert.Contains("Запуск: web_search", started.DisplayText);

        using var resDoc = JsonDocument.Parse("""
        {
          "phase": "tool_result",
          "data": "2 results found",
          "metadata": { "name": "web_search", "result": "2 results found" }
        }
        """);
        var finished = BrainEventParsers.ParseToolCallEvent(resDoc.RootElement);
        Assert.Equal("tool_result", finished.Phase);
        Assert.Equal("web_search", finished.ToolName);
        Assert.Contains("2 results found", finished.DisplayText);
    }
}
