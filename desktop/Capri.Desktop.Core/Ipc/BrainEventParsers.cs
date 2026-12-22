using System.Text.Encodings.Web;
using System.Text.Json;

namespace Capri.Desktop.Core.Ipc;

public sealed record ApprovalPromptModel(
    string ApprovalId,
    string ToolName,
    string Risk,
    string Summary,
    string Reason,
    string PrettyArgumentsJson);

public sealed record ChatFeedEntry(
    string Role,
    string Text,
    string TurnId = "",
    int Sequence = 0);

public sealed record ToolCallDisplayModel(
    string Phase,
    string ToolName,
    string Detail,
    string DisplayText);

/// <summary>
/// Parses Brain IPC JSON payloads into strongly-typed models for the WPF host, keeping field names
/// aligned with Python's CapriBrainService and SessionManager contracts.
/// </summary>
public static class BrainEventParsers
{
    private static readonly JsonSerializerOptions IndentedJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static ApprovalPromptModel ParseApprovalRequest(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object)
        {
            return new ApprovalPromptModel(string.Empty, "(unknown tool)", "ask", string.Empty, string.Empty, "{}");
        }

        string approvalId = GetStringOrEmpty(data, "approval_id");
        string toolName = GetStringOrEmpty(data, "tool_name");
        if (string.IsNullOrEmpty(toolName))
        {
            toolName = GetStringOrEmpty(data, "tool");
        }
        if (string.IsNullOrEmpty(toolName))
        {
            toolName = "(unknown tool)";
        }

        string risk = GetStringOrEmpty(data, "risk");
        if (string.IsNullOrEmpty(risk))
        {
            risk = "ask";
        }

        string summary = GetStringOrEmpty(data, "summary");
        string reason = GetStringOrEmpty(data, "reason");

        string argsJson = "{}";
        if (TryGetObjectOrArray(data, "arguments", out var argsEl) ||
            TryGetObjectOrArray(data, "args", out argsEl))
        {
            argsJson = FormatJsonValue(argsEl);
        }

        return new ApprovalPromptModel(approvalId, toolName, risk, summary, reason, argsJson);
    }

    public static IReadOnlyList<ChatFeedEntry> ParseSessionTurns(JsonElement loadResult)
    {
        var entries = new List<ChatFeedEntry>();
        if (loadResult.ValueKind != JsonValueKind.Object ||
            !loadResult.TryGetProperty("turns", out var turnsArr) ||
            turnsArr.ValueKind != JsonValueKind.Array)
        {
            return entries;
        }

        foreach (var turn in turnsArr.EnumerateArray())
        {
            if (turn.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            string turnId = GetStringOrEmpty(turn, "id");
            int seq = turn.TryGetProperty("sequence", out var seqEl)
                && seqEl.ValueKind == JsonValueKind.Number
                && seqEl.TryGetInt32(out var seqVal)
                ? seqVal
                : 0;

            string userText = GetStringOrEmpty(turn, "user_text");
            if (!string.IsNullOrWhiteSpace(userText))
            {
                entries.Add(new ChatFeedEntry("You", userText, turnId, seq));
            }

            if (turn.TryGetProperty("tools", out var toolsArr) && toolsArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var tool in toolsArr.EnumerateArray())
                {
                    if (tool.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }
                    string name = GetStringOrEmpty(tool, "name");
                    if (string.IsNullOrEmpty(name))
                    {
                        name = "tool";
                    }

                    string preview = GetStringOrEmpty(tool, "result");
                    if (string.IsNullOrWhiteSpace(preview))
                    {
                        preview = GetStringOrEmpty(tool, "args");
                    }
                    string text = string.IsNullOrWhiteSpace(preview)
                        ? $"[{name}]"
                        : $"[{name}] {Truncate(preview.Trim(), 160)}";
                    entries.Add(new ChatFeedEntry("Tool", text, turnId, seq));
                }
            }

            string assistantText = GetStringOrEmpty(turn, "assistant_text");
            if (!string.IsNullOrWhiteSpace(assistantText))
            {
                entries.Add(new ChatFeedEntry("Capri", assistantText, turnId, seq));
            }
        }

        return entries;
    }

    public static ToolCallDisplayModel ParseToolCallEvent(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object)
        {
            return new ToolCallDisplayModel("event", "tool", string.Empty, "[tool]");
        }

        string phase = GetStringOrEmpty(data, "phase");
        if (string.IsNullOrEmpty(phase))
        {
            phase = GetStringOrEmpty(data, "status");
        }
        if (string.IsNullOrEmpty(phase))
        {
            phase = "event";
        }

        string toolName = string.Empty;
        if (data.TryGetProperty("metadata", out var metaEl) && metaEl.ValueKind == JsonValueKind.Object)
        {
            toolName = GetStringOrEmpty(metaEl, "name");
        }
        if (string.IsNullOrEmpty(toolName))
        {
            toolName = GetStringOrEmpty(data, "name");
        }
        if (string.IsNullOrEmpty(toolName))
        {
            toolName = "tool";
        }

        string detail = GetStringOrEmpty(data, "data").Trim();
        if (detail.Length > 240)
        {
            detail = Truncate(detail, 240);
        }

        string display = phase switch
        {
            "tool_start" => string.IsNullOrEmpty(detail) ? $"Starting {toolName}" : $"[{toolName}] {detail}",
            "tool_result" => string.IsNullOrEmpty(detail) ? $"[{toolName} result]" : $"[{toolName} result] {detail}",
            _ => string.IsNullOrEmpty(detail) ? $"[{toolName}] ({phase})" : $"[{toolName} ({phase})] {detail}",
        };

        return new ToolCallDisplayModel(phase, toolName, detail, display);
    }

    private static string GetStringOrEmpty(JsonElement obj, string propName) =>
        obj.TryGetProperty(propName, out var prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString() ?? string.Empty
            : string.Empty;

    private static bool TryGetObjectOrArray(JsonElement obj, string propName, out JsonElement element)
    {
        if (obj.TryGetProperty(propName, out element) &&
            element.ValueKind is not JsonValueKind.Undefined and not JsonValueKind.Null)
        {
            return true;
        }
        element = default;
        return false;
    }

    private static string FormatJsonValue(JsonElement el)
    {
        if (el.ValueKind == JsonValueKind.String)
        {
            var raw = el.GetString() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(raw))
            {
                return "{}";
            }
            try
            {
                using var parsed = JsonDocument.Parse(raw);
                return JsonSerializer.Serialize(parsed.RootElement, IndentedJsonOptions);
            }
            catch (JsonException)
            {
                return raw;
            }
        }
        return JsonSerializer.Serialize(el, IndentedJsonOptions);
    }

    private static string Truncate(string s, int maxLen) =>
        s.Length <= maxLen ? s : s[..maxLen] + "...";
}
