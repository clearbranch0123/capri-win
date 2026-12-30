using System.Diagnostics;
using Capri.Desktop.Core.Config;
using Capri.Desktop.Core.Ipc;
using Capri.Desktop.Core.Supervision;
using Xunit;

namespace Capri.Desktop.Tests;

public sealed class CrossRuntimeE2ETests
{
    [Fact]
    public async Task Supervisor_And_IpcClients_Work_With_Live_PythonBrain_And_RustAvatar()
    {
        var repoRoot = RuntimeLocator.FindRepoRoot();
        Assert.False(string.IsNullOrEmpty(repoRoot), "Could not locate capri-win repository root.");

        var suffix = Guid.NewGuid().ToString("N")[..10];
        var cfgDir = Path.Combine(Path.GetTempPath(), $"capri_e2e_cfg_{suffix}");
        var runDir = Path.Combine(Path.GetTempPath(), $"capri_e2e_run_{suffix}");
        Directory.CreateDirectory(cfgDir);
        Directory.CreateDirectory(runDir);

        var brainPipe = $"capri-brain-cs-{suffix}";
        var avatarPipe = $"capri-avatar-cs-{suffix}";
        var deckPipe = $"capri-cyberdeck-cs-{suffix}";

        var avatarSpec = RuntimeLocator.ResolveAvatar(avatarPipe, deckPipe, headlessIpc: true, repoRoot: repoRoot);
        Assert.NotNull(avatarSpec);

        var opts = new SupervisorOptions(
            BrainPipeName: brainPipe,
            AvatarPipeName: avatarPipe,
            DesktopPipeName: deckPipe,
            EnableAvatar: true,
            AvatarHeadlessIpc: true,
            HeartbeatMs: 500,
            MaxRestartsPerMinute: 5,
            ShutdownGraceMs: 3000,
            ConfigDirOverride: cfgDir,
            RuntimeDirOverride: runDir,
            RepoRootOverride: repoRoot);

        try
        {
            await using var supervisor = new ChildProcessSupervisor(opts);
            await supervisor.StartAsync();

            Assert.NotNull(supervisor.BrainProcessId);
            Assert.NotNull(supervisor.AvatarProcessId);

            // 1. Live Brain IPC RPCs
            await using (var brain = new BrainIpcClient(brainPipe))
            {
                await brain.ConnectAsync(1500);

                var pong = await brain.PingAsync();
                Assert.True(pong.Result.GetProperty("pong").GetBoolean());

                var cfg = await brain.GetConfigAsync();
                Assert.Equal("ru", cfg.Result.GetProperty("config").GetProperty("ui").GetProperty("language").GetString());

                var patchErr = await Assert.ThrowsAsync<BrainRpcException>(() =>
                    brain.UpdateConfigAsync(new Dictionary<string, object?> { ["future_v03_host"] = new { x = 1 } }));
                Assert.Equal("invalid_patch", patchErr.Code);

                var created = await brain.CreateSessionAsync("C# E2E Session");
                var sid = created.Result.GetProperty("session").GetProperty("id").GetString();
                Assert.False(string.IsNullOrEmpty(sid));

                var listed = await brain.ListSessionsAsync(10);
                Assert.Contains(listed.Result.GetProperty("sessions").EnumerateArray(),
                    s => s.GetProperty("id").GetString() == sid);

                // Seed a persisted turn in the isolated SQLite DB and verify session.load `turns` parsing
                var pySeed = RuntimeLocator.ResolveBrain(brainPipe, repoRoot);
                var seedPsi = new ProcessStartInfo
                {
                    FileName = pySeed.FileName,
                    WorkingDirectory = repoRoot,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };
                seedPsi.ArgumentList.Add("-c");
                seedPsi.ArgumentList.Add(
                    "import sys; from capri.core.sessions import SessionManager; " +
                    "SessionManager().add_turn(sys.argv[1], 'Check status', 'All green', tools=[{'name': 'doctor', 'result': 'ok'}])");
                seedPsi.ArgumentList.Add(sid!);
                seedPsi.Environment["CAPRI_CONFIG_DIR"] = cfgDir;
                seedPsi.Environment["CAPRI_RUNTIME_DIR"] = runDir;
                using (var seedProc = Process.Start(seedPsi)!)
                {
                    Assert.True(seedProc.WaitForExit(5000));
                    Assert.Equal(0, seedProc.ExitCode);
                }

                var loaded = await brain.LoadSessionAsync(sid!);
                Assert.Equal(sid, loaded.Result.GetProperty("session").GetProperty("id").GetString());
                var entries = BrainEventParsers.ParseSessionTurns(loaded.Result);
                Assert.Equal(3, entries.Count);
                Assert.Equal(("You", "Check status"), (entries[0].Role, entries[0].Text));
                Assert.Equal("Tool", entries[1].Role);
                Assert.Contains("doctor", entries[1].Text);
                Assert.Equal(("Capri", "All green"), (entries[2].Role, entries[2].Text));

                var doctor = await brain.RunDoctorAsync();
                Assert.True(doctor.Result.GetProperty("items").GetArrayLength() >= 3);

                var voiceErr = await Assert.ThrowsAsync<BrainRpcException>(() =>
                    brain.CallAsync("voice.model_download", new { model_id = "unsupported-vosk-model" }));
                Assert.Equal("unknown_model", voiceErr.Code);
                Assert.False(voiceErr.Retryable);

                var contErr = await Assert.ThrowsAsync<BrainRpcException>(() =>
                    brain.StartVoiceAsync(mode: "continuous"));
                Assert.Equal("vosk_model_missing", contErr.Code);
                Assert.False(contErr.Retryable);

                // ConfigPatchBuilder + SetSecret live round-trip
                var snap = ConfigPatchBuilder.FromBrainConfig(cfg.Result.GetProperty("config"));
                snap.UiLanguage = "en";
                snap.ToolPolicy = "safe";
                var updated = await brain.UpdateConfigAsync(ConfigPatchBuilder.BuildPatch(snap));
                Assert.Equal("en", updated.Result.GetProperty("config").GetProperty("ui").GetProperty("language").GetString());
                Assert.Equal("safe", updated.Result.GetProperty("config").GetProperty("safety").GetProperty("tool_policy").GetString());

                await brain.SetSecretAsync("GROQ_API_KEY", "sk-e2e-phase3-secret");
                var cfgAfterSecret = await brain.GetConfigAsync();
                Assert.DoesNotContain("sk-e2e-phase3-secret", cfgAfterSecret.Result.GetRawText());
                Assert.Contains("sk-e2e-phase3-secret", File.ReadAllText(Path.Combine(cfgDir, ".env")));

                // v0.6.0 Stage 2 RPCs end-to-end (Capabilities, Onboarding SSRF guard, Organizer CRUD)
                var caps = await brain.GetCapabilitiesSnapshotAsync();
                Assert.True(caps.Ok);
                Assert.Equal(4, caps.Result.GetProperty("categories").GetArrayLength());

                var blockedVerify = await brain.VerifyOnboardingAsync(
                    provider: "deepseek",
                    baseUrl: "http://127.0.0.1:8080/admin",
                    model: "deepseek-flash");
                Assert.True(blockedVerify.Ok);
                Assert.False(blockedVerify.Result.GetProperty("ok").GetBoolean());
                Assert.Equal("invalid_url", blockedVerify.Result.GetProperty("code").GetString());

                var addedTodo = await brain.MutateOrganizerAsync(new Dictionary<string, object?>
                {
                    ["action"] = "add_note",
                    ["title"] = "E2E Todo Task",
                    ["kind"] = "todo",
                });
                var todoId = addedTodo.Result.GetProperty("note").GetProperty("id").GetString();
                Assert.False(string.IsNullOrWhiteSpace(todoId));

                var orgSnap = await brain.GetOrganizerSnapshotAsync(includeDone: false);
                Assert.Contains(orgSnap.Result.GetProperty("notes").EnumerateArray(),
                    n => n.GetProperty("id").GetString() == todoId);

                var toggled = await brain.MutateOrganizerAsync(new Dictionary<string, object?>
                {
                    ["action"] = "toggle_todo",
                    ["id"] = todoId,
                });
                Assert.True(toggled.Result.GetProperty("done").GetBoolean());

                var delTodo = await brain.MutateOrganizerAsync(new Dictionary<string, object?>
                {
                    ["action"] = "delete_note",
                    ["id"] = todoId,
                });
                Assert.True(delTodo.Result.GetProperty("deleted").GetBoolean());

                // Verify live Avatar IPC + DesktopCommandRouter end-to-end against both live runtimes
                var avatar = new AvatarIpcClient(avatarPipe);
                bool syncOk = false;
                for (int i = 0; i < 15 && !syncOk; i++)
                {
                    syncOk = await avatar.SendConfigSyncAsync(avatarLayer: "normal", uiLanguage: "ru");
                    if (!syncOk) await Task.Delay(100);
                }
                Assert.True(syncOk, "AvatarIpcClient failed to send config_sync to live Rust capri-avatar-win.");
                Assert.True(await avatar.SendStateAsync("thinking", text: "C# Host E2E"));
                Assert.True(await avatar.SendControlAsync("ping"));

                var router = new DesktopCommandRouter(new NoopHostActions(), avatar, brain);
                Assert.True((await router.HandleAsync(new DesktopCommand(1, "set_avatar_layer", AvatarLayer: "desktop"))).Ok);
                Assert.True((await router.HandleAsync(new DesktopCommand(1, "set_mode", Mode: "focus"))).Ok);
                Assert.True((await router.HandleAsync(new DesktopCommand(1, "focus_gate", Seconds: 60))).Ok);
                Assert.True((await router.HandleAsync(new DesktopCommand(1, "set_game_mode", Override: true))).Ok);
                Assert.True((await router.HandleAsync(new DesktopCommand(1, "voice_stop"))).Ok);
                Assert.True((await router.HandleAsync(new DesktopCommand(1, "voice_toggle"))).Ok);
                Assert.True((await router.HandleAsync(new DesktopCommand(1, "look_region"))).Ok);

                var deleted = await brain.DeleteSessionAsync(sid!);
                Assert.True(deleted.Result.GetProperty("deleted").GetBoolean());

                // 2. Manual RestartChildAsync(Brain) + SAME BrainIpcClient.ReconnectAsync round-trip
                int preRestartPid = supervisor.BrainProcessId!.Value;
                await supervisor.RestartChildAsync(ManagedChildKind.Brain);
                int postRestartPid = supervisor.BrainProcessId!.Value;
                Assert.NotEqual(preRestartPid, postRestartPid);

                await brain.ReconnectAsync(1500);
                var pongAfterRestart = await brain.PingAsync();
                Assert.True(pongAfterRestart.Result.GetProperty("pong").GetBoolean());
            }

            // 3. Crash recovery test: kill Brain PID and verify supervisor restarts it
            int oldBrainPid = supervisor.BrainProcessId!.Value;
            using (var oldProc = Process.GetProcessById(oldBrainPid))
            {
                oldProc.Kill(entireProcessTree: true);
                oldProc.WaitForExit(3000);
            }

            int? newBrainPid = null;
            var restartDeadline = DateTimeOffset.UtcNow.AddSeconds(10);
            while (DateTimeOffset.UtcNow < restartDeadline)
            {
                var cur = supervisor.BrainProcessId;
                if (cur is not null && cur != oldBrainPid)
                {
                    newBrainPid = cur;
                    break;
                }
                await Task.Delay(150);
            }
            Assert.NotNull(newBrainPid);

            await using (var reconnected = new BrainIpcClient(brainPipe))
            {
                Exception? lastEx = null;
                bool pinged = false;
                var connectDeadline = DateTimeOffset.UtcNow.AddSeconds(5);
                while (DateTimeOffset.UtcNow < connectDeadline && !pinged)
                {
                    try
                    {
                        await reconnected.ConnectAsync(500);
                        var p = await reconnected.PingAsync();
                        pinged = p.Result.GetProperty("pong").GetBoolean();
                    }
                    catch (Exception ex)
                    {
                        lastEx = ex;
                        await Task.Delay(150);
                    }
                }
                Assert.True(pinged, $"Reconnected Brain failed ping after restart: {lastEx?.Message}");
            }

            // 4. Graceful shutdown test: verify zero orphan child processes
            int finalBrainPid = supervisor.BrainProcessId!.Value;
            int finalAvatarPid = supervisor.AvatarProcessId!.Value;
            await supervisor.ShutdownAsync(3000);

            foreach (var pid in new[] { finalBrainPid, finalAvatarPid })
            {
                bool isGone = false;
                try
                {
                    using var p = Process.GetProcessById(pid);
                    isGone = p.WaitForExit(1500);
                }
                catch (ArgumentException)
                {
                    isGone = true;
                }
                Assert.True(isGone, $"Orphan child process PID {pid} survived ShutdownAsync.");
            }
        }
        finally
        {
            try { Directory.Delete(cfgDir, recursive: true); } catch { }
            try { Directory.Delete(runDir, recursive: true); } catch { }
        }
    }

    [Fact]
    public async Task Live_BrainService_ApprovalRequest_And_ToolCall_Parse_Cleanly_In_DesktopCore()
    {
        var repoRoot = RuntimeLocator.FindRepoRoot();
        Assert.False(string.IsNullOrEmpty(repoRoot));

        var suffix = Guid.NewGuid().ToString("N")[..10];
        var cfgDir = Path.Combine(Path.GetTempPath(), $"capri_ask_cfg_{suffix}");
        var runDir = Path.Combine(Path.GetTempPath(), $"capri_ask_run_{suffix}");
        Directory.CreateDirectory(cfgDir);
        Directory.CreateDirectory(runDir);

        var brainPipe = $"capri-brain-ask-{suffix}";
        var runnerPath = Path.Combine(cfgDir, "brain_ask_e2e.py");
        File.WriteAllText(
            runnerPath,
            """
            import asyncio
            from capri.brain.server import run_brain_server
            from capri.brain.service import CapriBrainService
            from capri.core.agent import AgentEvent

            async def main():
                svc = CapriBrainService()
                svc.agent.policy_engine.mode = "ask"

                async def _tool_chat(user_message: str, speak: bool = True, stream: bool = True, display_user_text=None):
                    yield AgentEvent("tool_start", "Запуск: run_shell", {"name": "run_shell", "args": "{\"command\": \"Write-Output 'e2e'\"}"})
                    allowed, _dec = await svc.agent.policy_engine.authorize("run_shell", {"command": "Write-Output 'e2e'"})
                    yield AgentEvent("tool_result", f"approved={allowed}", {"name": "run_shell", "result": f"approved={allowed}"})
                    has_att = 'SECRET_E2E_ATTACH_99' in user_message
                    yield AgentEvent("delta", f"Result:{allowed} attach={has_att}")
                    yield AgentEvent("done", f"Result:{allowed} attach={has_att}")

                svc.agent.chat = _tool_chat
                await run_brain_server(service=svc)

            if __name__ == "__main__":
                asyncio.run(main())
            """,
            NdjsonLineReader.Utf8NoBom);

        var baseBrain = RuntimeLocator.ResolveBrain(brainPipe, repoRoot);
        var opts = new SupervisorOptions(
            BrainPipeName: brainPipe,
            AvatarPipeName: $"capri-avatar-unused-{suffix}",
            DesktopPipeName: $"capri-deck-unused-{suffix}",
            EnableAvatar: false,
            HeartbeatMs: 500,
            ConfigDirOverride: cfgDir,
            RuntimeDirOverride: runDir,
            RepoRootOverride: repoRoot,
            BrainLaunchOverride: new RuntimeLaunchSpec(baseBrain.FileName, new[] { runnerPath }, repoRoot));

        try
        {
            await using var supervisor = new ChildProcessSupervisor(opts);
            await supervisor.StartAsync();

            await using var brain = new BrainIpcClient(brainPipe);
            await brain.ConnectAsync(1500);

            var proactiveTcs = new TaskCompletionSource<BrainEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
            brain.UnsolicitedEventReceived += ev =>
            {
                if (ev.EventType == "companion.proactive")
                {
                    proactiveTcs.TrySetResult(ev);
                }
            };

            ApprovalPromptModel? capturedPrompt = null;
            var toolEvents = new List<ToolCallDisplayModel>();
            var attachPath = Path.Combine(cfgDir, "e2e_note.txt");
            File.WriteAllText(attachPath, "SECRET_E2E_ATTACH_99", NdjsonLineReader.Utf8NoBom);

            var chatResp = await brain.SendChatAsync(
                "run live shell",
                source: "cyberdeck",
                attachments: new[] { new ChatAttachment(attachPath, "file") },
                onEvent: ev =>
                {
                    if (ev.EventType == "approval.request")
                    {
                        var model = BrainEventParsers.ParseApprovalRequest(ev.Data);
                        capturedPrompt = model;
                        _ = Task.Run(() => brain.RespondApprovalAsync(model.ApprovalId, approved: true));
                    }
                    else if (ev.EventType == "chat.tool_call")
                    {
                        lock (toolEvents)
                        {
                            toolEvents.Add(BrainEventParsers.ParseToolCallEvent(ev.Data));
                        }
                    }
                });

            Assert.Equal("completed", chatResp.Result.GetProperty("status").GetString());
            Assert.Equal("Result:True attach=True", chatResp.Result.GetProperty("text").GetString());

            Assert.NotNull(capturedPrompt);
            Assert.Equal("run_shell", capturedPrompt!.ToolName);
            Assert.Equal("mutating", capturedPrompt.Risk);
            Assert.Contains("Write-Output 'e2e'", capturedPrompt.PrettyArgumentsJson);

            Assert.Equal(2, toolEvents.Count);
            Assert.Equal(("tool_start", "run_shell"), (toolEvents[0].Phase, toolEvents[0].ToolName));
            Assert.Equal(("tool_result", "run_shell"), (toolEvents[1].Phase, toolEvents[1].ToolName));
            Assert.Contains("approved=True", toolEvents[1].DisplayText);

            var compResp = await brain.SendCompanionEventAsync(
                "avatar_interaction",
                interaction: "wall_hit",
                intensity: 0.92);
            Assert.True(compResp.Ok);
            Assert.True(compResp.Result.GetProperty("accepted").GetBoolean());
            Assert.True(compResp.Result.GetProperty("proactive_emitted").GetBoolean());

            var proactiveEv = await proactiveTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal("__event__", proactiveEv.RequestId);
            Assert.Equal("physics_reaction", proactiveEv.Data.GetProperty("kind").GetString());
            Assert.False(string.IsNullOrWhiteSpace(proactiveEv.Data.GetProperty("text").GetString()));

            await supervisor.ShutdownAsync(3000);
        }
        finally
        {
            try { Directory.Delete(cfgDir, recursive: true); } catch { }
            try { Directory.Delete(runDir, recursive: true); } catch { }
        }
    }

    private sealed class NoopHostActions : IDesktopHostActions
    {
        public void ShowMainWindow() { }
        public void HideMainWindow() { }
        public void ToggleMainWindow() { }
        public void OpenQuickAsk() { }
        public void RequestQuit() { }
        public void TriggerLookRegion() { }
        public void ToggleVoice() { }
        public void OpenSettings() { }
        public void OpenAvatarMenu(AvatarMenuSnapshot menu) { }
        public void OnAvatarBounds(AvatarBoundsSnapshot bounds) { }
        public void OnAvatarInteraction(AvatarInteractionEvent interaction) { }
        public void OnAvatarFilesDropped(IReadOnlyList<string> files) { }
    }
}
