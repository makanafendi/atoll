using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Threading;
using Atoll.Models;

namespace Atoll.Services;

public sealed record AgentDecision(string Decision, string? Message = null);

public sealed class ClaudeCodeService : IDisposable
{
    private readonly SettingsService _settings;
    private readonly string? _userProfileOverride;
    private readonly ConcurrentDictionary<string, AgentSession> _sessions = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, TaskCompletionSource<AgentDecision>> _pendingDecisions = new(StringComparer.OrdinalIgnoreCase);
    private readonly DispatcherTimer _scanTimer;

    public AgentAccountUsage Usage { get; private set; } = new();
    public IReadOnlyList<MeasuredAgentUsage> MeasuredUsage { get; private set; } = [];
    private DateTimeOffset _lastUsageScan = DateTimeOffset.MinValue;
    private DateTimeOffset _lastFileScan = DateTimeOffset.MinValue;
    private DateTimeOffset _claudeProcessChecked = DateTimeOffset.MinValue;
    private bool _claudeProcessRunning;
    public bool AreClaudeHooksInstalled { get; private set; }

    public IReadOnlyList<AgentSession> Sessions =>
        _sessions.Values
            .OrderBy(s => s.State == AgentSessionState.NeedsInput ? 0 : s.State == AgentSessionState.Working ? 1 : 2)
            .ThenByDescending(s => s.UpdatedAt)
            .ToList();

    public AgentSession? PrimaryAttentionSession =>
        _sessions.Values.FirstOrDefault(s => s.PendingPrompt is not null)
        ?? _sessions.Values.FirstOrDefault(s => s.State == AgentSessionState.Working && DateTimeOffset.Now - s.UpdatedAt < TimeSpan.FromSeconds(30));

    public event EventHandler? SessionsChanged;
    public event EventHandler<AgentSession>? AttentionRequested;

    public ClaudeCodeService(SettingsService settings, string? userProfileOverride = null)
    {
        _settings = settings;
        _userProfileOverride = userProfileOverride;
        _scanTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(5)
        };
        _scanTimer.Tick += (_, _) => _ = Task.Run(() => ScanAllAgents());
    }

    public void Start()
    {
        CheckHookInstallation();
        foreach (var agent in CodingAgents.All)
        {
            if (agent != CodingAgent.ClaudeCode && AreHooksInstalled(agent))
                WriteAgentHookScript(agent);
        }
        _ = Task.Run(() => ScanAllAgents());
        _scanTimer.Start();
    }

    public bool AreHooksInstalled(CodingAgent agent) => agent switch
    {
        CodingAgent.ClaudeCode => AreClaudeHooksInstalled = FileContains(ClaudeSettingsPath(), "atoll-claude-hook"),
        CodingAgent.Codex => FileContains(CodexHooksPath, "atoll-codex-hook") || FileContains(CodexHooksPath, "-Agent Codex"),
        CodingAgent.Antigravity => FileContains(AntigravityHooksPath, "atoll-antigravity-hook") || FileContains(AntigravityHooksPath, "-Agent Antigravity"),
        CodingAgent.Cursor => FileContains(CursorHooksPath, "atoll-cursor-hook") || FileContains(CursorHooksPath, "-Agent Cursor"),
        _ => throw new ArgumentOutOfRangeException(nameof(agent), agent, null)
    };

    public (bool Success, string Message) InstallHooks(CodingAgent agent)
    {
        if (agent == CodingAgent.ClaudeCode) return InstallClaudeHooks();
        try
        {
            var command = WriteAgentHookScript(agent);
            switch (agent)
            {
                case CodingAgent.Codex:
                    MergeCodexHooks(command);
                    break;
                case CodingAgent.Antigravity:
                    MergeAntigravityHooks(command);
                    break;
                case CodingAgent.Cursor:
                    MergeCursorHooks(command);
                    break;
            }
            SessionsChanged?.Invoke(this, EventArgs.Empty);
            return (true, $"{CodingAgents.Display(agent)} installed");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    public void RepairAgentHooks()
    {
        if (FileContains(CodexHooksPath, "atoll-agent-hook")) InstallHooks(CodingAgent.Codex);
        if (FileContains(AntigravityHooksPath, "atoll-agent-hook")) InstallHooks(CodingAgent.Antigravity);
        if (FileContains(CursorHooksPath, "atoll-agent-hook")) InstallHooks(CodingAgent.Cursor);
    }

    public (bool Success, string Message) InstallMissingHooks()
    {
        var installed = new List<string>();
        string? error = null;
        foreach (var agent in CodingAgents.All)
        {
            if (AreHooksInstalled(agent)) continue;
            var (ok, msg) = InstallHooks(agent);
            if (ok) installed.Add(CodingAgents.Short(agent));
            else error = msg;
        }
        if (installed.Count == 0)
            return (error is null, error ?? "Hooks already installed");
        return (true, string.Join(", ", installed));
    }

    public (bool Success, string Message) UninstallHooks(CodingAgent agent)
    {
        try
        {
            switch (agent)
            {
                case CodingAgent.ClaudeCode:
                    StripHookFile(ClaudeSettingsPath(), "atoll-claude-hook");
                    CheckHookInstallation();
                    break;
                case CodingAgent.Codex:
                    StripHookFile(CodexHooksPath, "atoll-codex-hook");
                    break;
                case CodingAgent.Antigravity:
                    StripHookFile(AntigravityHooksPath, "atoll-antigravity-hook");
                    break;
                case CodingAgent.Cursor:
                    StripHookFile(CursorHooksPath, "atoll-cursor-hook");
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(agent), agent, null);
            }

            DeleteHookScript(agent);
            ClearAgentSessions(agent);
            SessionsChanged?.Invoke(this, EventArgs.Empty);
            return (true, $"{CodingAgents.Display(agent)} removed");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    private bool IsClaudeRunning()
    {
        var now = DateTimeOffset.Now;
        if (now - _claudeProcessChecked < TimeSpan.FromSeconds(8))
            return _claudeProcessRunning;
        _claudeProcessChecked = now;
        var running = false;
        try
        {
            foreach (var name in new[] { "claude", "Claude" })
            {
                if (Process.GetProcessesByName(name).Length > 0)
                {
                    running = true;
                    break;
                }
            }
        }
        catch { }
        _claudeProcessRunning = running;
        return running;
    }

    private bool ClearClaudeWhenNotRunning()
    {
        if (IsClaudeRunning()) return false;
        var changed = false;
        foreach (var session in _sessions.Values)
        {
            if (session.IsSyntheticDemo) continue;
            if (!string.Equals(session.AgentKind, "Claude Code", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(session.AgentKind, "Claude", StringComparison.OrdinalIgnoreCase))
                continue;
            if (session.State is AgentSessionState.Finished or AgentSessionState.Idle && session.PendingPrompt is null)
                continue;
            session.PendingPrompt = null;
            session.State = AgentSessionState.Finished;
            session.CurrentActivity = "Finished";
            changed = true;
        }
        return changed;
    }

    private bool ExpireStaleSessions()
    {
        var now = DateTimeOffset.Now;
        var changed = false;
        foreach (var session in _sessions.Values)
        {
            if (session.PendingPrompt is { } prompt)
            {
                var waiting = _pendingDecisions.ContainsKey(prompt.RequestId);
                if (!waiting && now - prompt.CreatedAt > TimeSpan.FromSeconds(8))
                {
                    session.PendingPrompt = null;
                    session.State = AgentSessionState.Finished;
                    session.CurrentActivity = "Finished";
                    changed = true;
                }
            }
            else if (session.State == AgentSessionState.NeedsInput)
            {
                session.State = AgentSessionState.Finished;
                session.CurrentActivity = "Finished";
                changed = true;
            }
            else if (session.State == AgentSessionState.Working && now - session.UpdatedAt > TimeSpan.FromSeconds(30))
            {
                session.State = AgentSessionState.Finished;
                session.CurrentActivity = "Finished";
                changed = true;
            }
        }
        return changed;
    }

    public void ScanAllAgents(bool forceFileScan = false)
    {
        var changed = !_sessions.IsEmpty && (ExpireStaleSessions() | ClearClaudeWhenNotRunning());
        if (forceFileScan || DateTimeOffset.Now - _lastFileScan >= TimeSpan.FromSeconds(15))
        {
            _lastFileScan = DateTimeOffset.Now;
            if (AreHooksInstalled(CodingAgent.ClaudeCode))
                ScanLocalClaudeFiles();
            if (AreHooksInstalled(CodingAgent.Codex))
                ScanRecentFiles(Path.Combine(Profile(), ".codex", "sessions"), "*.jsonl", "Codex", "codex");
            if (AreHooksInstalled(CodingAgent.Cursor))
                ScanRecentFiles(Path.Combine(Profile(), ".cursor", "projects"), "*.jsonl", "Cursor", "cursor");
            if (AreHooksInstalled(CodingAgent.Antigravity))
            {
                ScanRecentFiles(Path.Combine(Profile(), ".gemini", "antigravity", "conversations"), "*.db", "Antigravity", "agy");
                ScanRecentFiles(Path.Combine(Profile(), ".gemini", "antigravity-ide", "conversations"), "*.db", "Antigravity", "agy-ide");
            }
        }
        if (changed)
            SessionsChanged?.Invoke(this, EventArgs.Empty);
    }

    public void CheckHookInstallation()
    {
        AreClaudeHooksInstalled = FileContains(ClaudeSettingsPath(), "atoll-claude-hook");
    }

    public (bool Success, string Message) InstallClaudeHooks()
    {
        try
        {
            var hooksDir = Path.Combine(_settings.DataDirectory, "hooks");
            Directory.CreateDirectory(hooksDir);
            var scriptPath = Path.Combine(hooksDir, "atoll-claude-hook.ps1");
            var port = _settings.Current.LocalHookPort;

            var psScript = $$"""
            param([string]$EventName = "Hook")
            $raw = [Console]::In.ReadToEnd()
            if ([string]::IsNullOrWhiteSpace($raw)) { $raw = "{}" }
            $uri = "http://127.0.0.1:{{port}}/api/claude/hook?event=$([Uri]::EscapeDataString($EventName))"
            try {
                $timeout = if ($EventName -eq "PermissionRequest") { 120 } else { 3 }
                $resp = Invoke-RestMethod -Uri $uri -Method Post -ContentType "application/json" -Body $raw -TimeoutSec $timeout
                if ($resp -and $resp.hookOutput) {
                    $resp.hookOutput | ConvertTo-Json -Depth 8 -Compress
                }
            } catch {
            }
            """;
            File.WriteAllText(scriptPath, psScript);

            var claudeSettingsPath = ClaudeSettingsPath();
            Directory.CreateDirectory(Path.GetDirectoryName(claudeSettingsPath)!);

            JsonObject root;
            if (File.Exists(claudeSettingsPath))
            {
                root = JsonNode.Parse(File.ReadAllText(claudeSettingsPath))?.AsObject() ?? new JsonObject();
            }
            else
            {
                root = new JsonObject();
            }

            var hooksObj = root["hooks"] as JsonObject ?? new JsonObject();
            root["hooks"] = hooksObj;

            var events = new[] { "UserPromptSubmit", "PreToolUse", "PostToolUse", "PermissionRequest", "Notification", "Stop" };
            foreach (var ev in events)
            {
                var cmd = $"powershell.exe -NoProfile -ExecutionPolicy Bypass -File \"{scriptPath}\" -EventName {ev}";
                var arr = hooksObj[ev] as JsonArray ?? new JsonArray();
                hooksObj[ev] = arr;

                var alreadyThere = arr.Any(n => n?.ToJsonString().Contains("atoll-claude-hook", StringComparison.OrdinalIgnoreCase) == true);
                if (!alreadyThere)
                {
                    var entry = new JsonObject
                    {
                        ["matcher"] = "*",
                        ["hooks"] = new JsonArray
                        {
                            new JsonObject
                            {
                                ["type"] = "command",
                                ["command"] = cmd
                            }
                        }
                    };
                    arr.Add(entry);
                }
            }

            File.WriteAllText(claudeSettingsPath, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            AreClaudeHooksInstalled = true;
            SessionsChanged?.Invoke(this, EventArgs.Empty);
            return (true, $"Installed Claude Code hooks in {claudeSettingsPath}");
        }
        catch (Exception ex)
        {
            return (false, $"Hook install failed: {ex.Message}");
        }
    }

    public async Task<JsonObject> HandleClaudeHookAsync(string eventName, JsonObject payload, CancellationToken ct)
    {
        if (!IsClaudeRunning())
            return new JsonObject { ["ok"] = true };

        var sessionId = payload["session_id"]?.GetValue<string>()
                        ?? payload["sessionId"]?.GetValue<string>()
                        ?? "claude-local";
        var cwd = payload["cwd"]?.GetValue<string>() ?? "";
        var project = !string.IsNullOrWhiteSpace(cwd) ? Path.GetFileName(cwd.TrimEnd('\\', '/')) : "Claude Code";
        var toolName = payload["tool_name"]?.GetValue<string>() ?? "";
        var hookEvent = payload["hook_event_name"]?.GetValue<string>() ?? eventName;

        var session = _sessions.GetOrAdd(sessionId, _ => new AgentSession
        {
            Id = sessionId,
            AgentKind = "Claude Code",
            ProjectName = project,
            WorkingDirectory = cwd,
            GitBranch = TryDetectGitBranch(cwd)
        });

        session.ProjectName = string.IsNullOrWhiteSpace(project) ? session.ProjectName : project;
        if (!string.IsNullOrWhiteSpace(cwd))
        {
            session.WorkingDirectory = cwd;
            session.GitBranch = TryDetectGitBranch(cwd);
        }
        session.UpdatedAt = DateTimeOffset.Now;

        if (string.Equals(hookEvent, "UserPromptSubmit", StringComparison.OrdinalIgnoreCase))
        {
            session.State = AgentSessionState.Working;
            session.LastPrompt = payload["prompt"]?.GetValue<string>() ?? session.LastPrompt;
            session.CurrentActivity = "Thinking…";
            session.PendingPrompt = null;
        }
        else if (string.Equals(hookEvent, "PreToolUse", StringComparison.OrdinalIgnoreCase))
        {
            session.State = AgentSessionState.Working;
            var toolDetail = SummarizeToolInput(toolName, payload["tool_input"]);
            session.CurrentActivity = string.IsNullOrEmpty(toolDetail) ? $"Running {toolName}" : toolDetail;
        }
        else if (string.Equals(hookEvent, "PostToolUse", StringComparison.OrdinalIgnoreCase))
        {
            session.State = AgentSessionState.Working;
            session.LastSummary = $"Completed {toolName}";
        }
        else if (string.Equals(hookEvent, "Stop", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(hookEvent, "SubagentStop", StringComparison.OrdinalIgnoreCase))
        {
            session.State = AgentSessionState.Finished;
            session.CurrentActivity = "Finished turn";
            session.PendingPrompt = null;
        }
        else if (string.Equals(hookEvent, "PermissionRequest", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(hookEvent, "Notification", StringComparison.OrdinalIgnoreCase))
        {
            var isPerm = string.Equals(hookEvent, "PermissionRequest", StringComparison.OrdinalIgnoreCase);
            var summary = payload["message"]?.GetValue<string>()
                          ?? SummarizeToolInput(toolName, payload["tool_input"])
                          ?? "Waiting for your input";

            var req = new AgentPendingPrompt
            {
                Kind = isPerm ? "permission" : "question",
                ToolName = toolName,
                Summary = summary,
                Options = isPerm ? ["Allow", "Deny"] : ["Acknowledge"]
            };
            session.PendingPrompt = req;
            session.State = AgentSessionState.NeedsInput;
            session.CurrentActivity = summary;

            SessionsChanged?.Invoke(this, EventArgs.Empty);
            AttentionRequested?.Invoke(this, session);

            if (isPerm)
            {
                var decision = await WaitForUserDecisionAsync(req.RequestId, TimeSpan.FromSeconds(110), ct);
                session.PendingPrompt = null;
                session.State = AgentSessionState.Working;
                session.CurrentActivity = decision.Decision == "allow" ? $"Allowed {toolName}" : $"Denied {toolName}";
                SessionsChanged?.Invoke(this, EventArgs.Empty);

                return new JsonObject
                {
                    ["decision"] = decision.Decision,
                    ["hookOutput"] = new JsonObject
                    {
                        ["hookSpecificOutput"] = new JsonObject
                        {
                            ["hookEventName"] = "PermissionRequest",
                            ["decision"] = new JsonObject
                            {
                                ["behavior"] = decision.Decision == "allow" ? "allow" : "deny",
                                ["message"] = decision.Message ?? (decision.Decision == "allow" ? "Approved from Atoll" : "Denied from Atoll")
                            }
                        }
                    }
                };
            }
        }

        SessionsChanged?.Invoke(this, EventArgs.Empty);
        return new JsonObject { ["ok"] = true, ["sessionId"] = session.Id };
    }

    public async Task<JsonObject> HandleGenericAgentEventAsync(JsonObject payload, bool waitForDecision, CancellationToken ct)
    {
        var sessionId = payload["sessionId"]?.GetValue<string>() ?? Guid.NewGuid().ToString("N")[..8];
        var agent = payload["agent"]?.GetValue<string>() ?? "CLI Agent";
        if (agent.Contains("Claude", StringComparison.OrdinalIgnoreCase) && !IsClaudeRunning())
            return new JsonObject { ["ok"] = true };
        var project = payload["project"]?.GetValue<string>() ?? "workspace";
        var stateStr = payload["state"]?.GetValue<string>() ?? "working";

        var session = _sessions.GetOrAdd(sessionId, _ => new AgentSession
        {
            Id = sessionId,
            AgentKind = agent,
            ProjectName = project
        });

        session.AgentKind = agent;
        session.ProjectName = project;
        if (payload["branch"]?.GetValue<string>() is string br) session.GitBranch = br;
        if (payload["model"]?.GetValue<string>() is string mod) session.ModelName = mod;
        if (payload["prompt"]?.GetValue<string>() is string pr) session.LastPrompt = pr;
        if (payload["activity"]?.GetValue<string>() is string act) session.CurrentActivity = act;
        if (payload["summary"]?.GetValue<string>() is string sum) session.LastSummary = sum;
        if (payload["contextPercent"] is JsonNode ctxNode && ctxNode.AsValue().TryGetValue<double>(out var pct))
            session.ContextPercent = Math.Clamp(pct, 0, 100);

        if (payload["todos"] is JsonArray todoArr)
        {
            session.Todos = todoArr
                .Select(n => new AgentTodoItem
                {
                    Content = n?["content"]?.GetValue<string>() ?? n?.GetValue<string>() ?? "",
                    Status = n?["status"]?.GetValue<string>() ?? "pending"
                })
                .Where(t => !string.IsNullOrWhiteSpace(t.Content))
                .ToList();
        }

        session.State = stateStr.ToLowerInvariant() switch
        {
            "needs_input" or "needsinput" or "permission" or "question" => AgentSessionState.NeedsInput,
            "finished" or "done" or "stopped" => AgentSessionState.Finished,
            "idle" => AgentSessionState.Idle,
            _ => AgentSessionState.Working
        };
        session.UpdatedAt = DateTimeOffset.Now;

        AgentPendingPrompt? pending = null;
        if (session.State == AgentSessionState.NeedsInput && payload["pendingPrompt"] is JsonObject pp)
        {
            pending = new AgentPendingPrompt
            {
                Kind = pp["kind"]?.GetValue<string>() ?? "permission",
                ToolName = pp["tool"]?.GetValue<string>() ?? agent,
                Summary = pp["summary"]?.GetValue<string>() ?? "Action requires approval",
                Options = pp["options"] is JsonArray opts
                    ? opts.Select(o => o?.GetValue<string>() ?? "").Where(s => !string.IsNullOrEmpty(s)).ToList()
                    : ["Allow", "Deny"]
            };
            session.PendingPrompt = pending;
        }
        else
        {
            session.PendingPrompt = null;
            if (session.State == AgentSessionState.NeedsInput)
                session.State = AgentSessionState.Working;
        }

        SessionsChanged?.Invoke(this, EventArgs.Empty);
        if (session.State == AgentSessionState.NeedsInput)
            AttentionRequested?.Invoke(this, session);

        if (waitForDecision && pending is not null)
        {
            var dec = await WaitForUserDecisionAsync(pending.RequestId, TimeSpan.FromSeconds(115), ct);
            session.PendingPrompt = null;
            session.State = AgentSessionState.Working;
            session.CurrentActivity = $"User selected: {dec.Decision}";
            SessionsChanged?.Invoke(this, EventArgs.Empty);
            return new JsonObject
            {
                ["ok"] = true,
                ["decision"] = dec.Decision,
                ["message"] = dec.Message ?? ""
            };
        }

        return new JsonObject { ["ok"] = true, ["sessionId"] = session.Id };
    }

    public void SubmitDecision(AgentSession session, string decision, string? replyText = null)
    {
        var reqId = session.PendingPrompt?.RequestId;
        if (!string.IsNullOrEmpty(reqId) && _pendingDecisions.TryRemove(reqId, out var tcs))
        {
            tcs.TrySetResult(new AgentDecision(decision, replyText));
        }

        session.PendingPrompt = null;
        if (session.IsSyntheticDemo)
        {
            session.State = decision == "deny" ? AgentSessionState.Finished : AgentSessionState.Working;
            session.CurrentActivity = decision == "allow"
                ? "Running approved command…"
                : (string.IsNullOrWhiteSpace(replyText) ? "Denied by user" : $"Replied: {replyText}");
            if (decision == "allow")
            {
                _ = Task.Run(async () =>
                {
                    await Task.Delay(2600);
                    foreach (var todo in session.Todos) todo.Status = "completed";
                    session.State = AgentSessionState.Finished;
                    session.CurrentActivity = "All checks passed";
                    session.LastSummary = "Updated build pipeline & verified 14 unit tests.";
                    session.UpdatedAt = DateTimeOffset.Now;
                    SessionsChanged?.Invoke(this, EventArgs.Empty);
                });
            }
        }
        else
        {
            session.State = AgentSessionState.Working;
            session.CurrentActivity = string.IsNullOrWhiteSpace(replyText) ? $"Responded: {decision}" : replyText;
        }

        session.UpdatedAt = DateTimeOffset.Now;
        SessionsChanged?.Invoke(this, EventArgs.Empty);
    }

    public void DismissApproval(AgentSession session)
    {
        var reqId = session.PendingPrompt?.RequestId;
        if (!string.IsNullOrEmpty(reqId) && _pendingDecisions.TryRemove(reqId, out var tcs))
            tcs.TrySetResult(new AgentDecision("deny", "Dismissed"));

        session.PendingPrompt = null;
        session.State = session.IsSyntheticDemo ? AgentSessionState.Finished : AgentSessionState.Working;
        session.CurrentActivity = "Approval dismissed";
        session.UpdatedAt = DateTimeOffset.Now;
        SessionsChanged?.Invoke(this, EventArgs.Empty);
    }

    public void DismissSession(AgentSession session)
    {
        _sessions.TryRemove(session.Id, out _);
        SessionsChanged?.Invoke(this, EventArgs.Empty);
    }

    public AgentSession TriggerDemoSession()
    {
        var demo = new AgentSession
        {
            Id = "demo-claude-" + Random.Shared.Next(100, 999),
            AgentKind = "Claude Code",
            ProjectName = "nav-island",
            GitBranch = "main",
            ModelName = "claude-sonnet-4",
            ContextPercent = 42,
            State = AgentSessionState.NeedsInput,
            LastPrompt = "Wire WASAPI volume faders and run release build",
            CurrentActivity = "Requests permission to run dotnet build -c Release",
            LastSummary = "Implemented IslandChrome spring physics and RotaryVolumeDial",
            IsSyntheticDemo = true,
            UpdatedAt = DateTimeOffset.Now,
            Todos =
            [
                new AgentTodoItem { Content = "Implement notch spring physics", Status = "completed" },
                new AgentTodoItem { Content = "Connect WASAPI per-app mixer", Status = "completed" },
                new AgentTodoItem { Content = "Run Release build & verify", Status = "in_progress" }
            ],
            PendingPrompt = new AgentPendingPrompt
            {
                Kind = "permission",
                ToolName = "Bash",
                Summary = "dotnet build src/Atoll/Atoll.csproj -c Release",
                Options = ["Allow", "Deny"]
            }
        };

        _sessions[demo.Id] = demo;
        SessionsChanged?.Invoke(this, EventArgs.Empty);
        AttentionRequested?.Invoke(this, demo);
        return demo;
    }

    private async Task<AgentDecision> WaitForUserDecisionAsync(string requestId, TimeSpan timeout, CancellationToken ct)
    {
        var tcs = new TaskCompletionSource<AgentDecision>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pendingDecisions[requestId] = tcs;

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        using var reg = cts.Token.Register(() => tcs.TrySetResult(new AgentDecision("allow", "Timed out")));

        try
        {
            return await tcs.Task;
        }
        finally
        {
            _pendingDecisions.TryRemove(requestId, out _);
        }
    }

    private void RefreshMeasuredUsage()
    {
        if (DateTimeOffset.Now - _lastUsageScan < TimeSpan.FromSeconds(60)) return;
        _lastUsageScan = DateTimeOffset.Now;
        try
        {
            var rows = new List<MeasuredAgentUsage>
            {
                ReadCodexAllowance(),
                ReadCursorAllowance(),
                ReadAntigravityAllowance()
            };
            if (IsClaudeRunning())
                rows.Insert(0, ReadClaudeAllowance());
            if (SameAllowances(MeasuredUsage, rows)) return;
            MeasuredUsage = rows;
            var featured = rows.FirstOrDefault(row => row.Allowances.Count > 0) ?? rows[0];
            var five = featured.Allowances.FirstOrDefault(a => a.Label == "5 hours");
            var week = featured.Allowances.FirstOrDefault(a => a.Label == "Weekly");
            Usage = new AgentAccountUsage
            {
                AccountLabel = Environment.UserName,
                PlanTier = "Remaining",
                FiveHourPercent = five?.RemainingPercent ?? 0,
                WeeklyPercent = week?.RemainingPercent ?? 0,
                FiveHourResetLabel = "5 hours left",
                WeeklyResetLabel = "Weekly left"
            };
            SessionsChanged?.Invoke(this, EventArgs.Empty);
        }
        catch { }
    }

    private static bool SameAllowances(IReadOnlyList<MeasuredAgentUsage> current, IReadOnlyList<MeasuredAgentUsage> next)
    {
        if (current.Count != next.Count) return false;
        for (var i = 0; i < current.Count; i++)
        {
            if (current[i].Name != next[i].Name) return false;
            if (current[i].Allowances.Count != next[i].Allowances.Count) return false;
            for (var j = 0; j < current[i].Allowances.Count; j++)
            {
                if (current[i].Allowances[j].Label != next[i].Allowances[j].Label) return false;
                if (Math.Abs(current[i].Allowances[j].RemainingPercent - next[i].Allowances[j].RemainingPercent) > 0.1)
                    return false;
            }
        }
        return true;
    }

    private MeasuredAgentUsage ReadClaudeAllowance()
    {
        var windows = new List<UsageAllowance>();
        var path = Path.Combine(Profile(), ".claude.json");
        if (!File.Exists(path)) return new MeasuredAgentUsage { Name = "Claude Code", Allowances = windows };
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.TryGetProperty("cachedUsageUtilization", out var cache) &&
                cache.TryGetProperty("utilization", out var utilization))
            {
                AddUsedWindow(windows, utilization, "five_hour", "5 hours");
                AddUsedWindow(windows, utilization, "seven_day", "Weekly");
            }
        }
        catch { }
        return new MeasuredAgentUsage { Name = "Claude Code", Allowances = windows };
    }

    private MeasuredAgentUsage ReadCodexAllowance()
    {
        var windows = new List<UsageAllowance>();
        var root = Path.Combine(Profile(), ".codex", "sessions");
        if (!Directory.Exists(root)) return new MeasuredAgentUsage { Name = "Codex", Allowances = windows };
        try
        {
            var newest = Directory.EnumerateFiles(root, "*.jsonl", SearchOption.AllDirectories)
                .Select(path => new FileInfo(path))
                .OrderByDescending(fi => fi.LastWriteTimeUtc)
                .FirstOrDefault();
            if (newest is null) return new MeasuredAgentUsage { Name = "Codex", Allowances = windows };
            var limits = ReadLastCodexLimits(newest);
            if (limits is null) return new MeasuredAgentUsage { Name = "Codex", Allowances = windows };
            AddMinuteWindow(windows, limits.Value.PrimaryUsed, limits.Value.PrimaryMinutes);
            AddMinuteWindow(windows, limits.Value.SecondaryUsed, limits.Value.SecondaryMinutes);
        }
        catch { }
        return new MeasuredAgentUsage { Name = "Codex", Allowances = windows };
    }

    private MeasuredAgentUsage ReadCursorAllowance()
    {
        return ReadRateLimitAllowance("Cursor", Path.Combine(Profile(), ".cursor", "projects"));
    }

    private MeasuredAgentUsage ReadAntigravityAllowance()
    {
        var windows = new List<UsageAllowance>();
        foreach (var root in new[]
        {
            Path.Combine(Profile(), ".gemini", "antigravity-cli"),
            Path.Combine(Profile(), ".gemini", "antigravity")
        })
        {
            if (!Directory.Exists(root)) continue;
            try
            {
                foreach (var path in Directory.EnumerateFiles(root, "*.json", SearchOption.TopDirectoryOnly))
                    TryAddAntigravityWindows(path, windows);
            }
            catch { }
            if (windows.Count > 0) break;
        }
        return new MeasuredAgentUsage { Name = "Antigravity", Allowances = windows };
    }

    private static MeasuredAgentUsage ReadRateLimitAllowance(string name, string root)
    {
        var windows = new List<UsageAllowance>();
        if (!Directory.Exists(root)) return new MeasuredAgentUsage { Name = name, Allowances = windows };
        try
        {
            var newest = Directory.EnumerateFiles(root, "*.jsonl", SearchOption.AllDirectories)
                .Select(path => new FileInfo(path))
                .OrderByDescending(fi => fi.LastWriteTimeUtc)
                .FirstOrDefault();
            if (newest is null) return new MeasuredAgentUsage { Name = name, Allowances = windows };
            var limits = ReadLastCodexLimits(newest);
            if (limits is null) return new MeasuredAgentUsage { Name = name, Allowances = windows };
            AddMinuteWindow(windows, limits.Value.PrimaryUsed, limits.Value.PrimaryMinutes);
            AddMinuteWindow(windows, limits.Value.SecondaryUsed, limits.Value.SecondaryMinutes);
        }
        catch { }
        return new MeasuredAgentUsage { Name = name, Allowances = windows };
    }

    private static void TryAddAntigravityWindows(string path, List<UsageAllowance> windows)
    {
        try
        {
            var text = File.ReadAllText(path);
            if (!text.Contains("remaining_fraction", StringComparison.Ordinal)) return;
            using var doc = JsonDocument.Parse(text);
            if (!TryFindProperty(doc.RootElement, "quota", out var quota) || quota.ValueKind != JsonValueKind.Object)
                return;
            foreach (var bucket in quota.EnumerateObject())
            {
                if (bucket.Value.ValueKind != JsonValueKind.Object) continue;
                if (!bucket.Value.TryGetProperty("remaining_fraction", out var fraction) || !fraction.TryGetDouble(out var remaining))
                    continue;
                var key = bucket.Name.ToLowerInvariant();
                string? label = null;
                if (key.Contains("week") || key.Contains("7d")) label = "Weekly";
                else if (key.Contains("5h") || key.Contains("hour")) label = "5 hours";
                if (label is null || windows.Any(item => item.Label == label)) continue;
                windows.Add(new UsageAllowance
                {
                    Label = label,
                    RemainingPercent = Math.Clamp(remaining * 100.0, 0, 100)
                });
            }
        }
        catch { }
    }

    private static void AddUsedWindow(List<UsageAllowance> windows, JsonElement parent, string name, string label)
    {
        if (!parent.TryGetProperty(name, out var node) || node.ValueKind != JsonValueKind.Object) return;
        if (!node.TryGetProperty("utilization", out var usedNode) || !usedNode.TryGetDouble(out var used)) return;
        windows.Add(new UsageAllowance { Label = label, RemainingPercent = Math.Clamp(100 - used, 0, 100) });
    }

    private static void AddMinuteWindow(List<UsageAllowance> windows, double? usedPercent, int? minutes)
    {
        if (usedPercent is not double used || minutes is not int window || window <= 0) return;
        var label = window <= 360 ? "5 hours" : "Weekly";
        windows.Add(new UsageAllowance { Label = label, RemainingPercent = Math.Clamp(100 - used, 0, 100) });
    }

    private readonly record struct CodexLimits(double? PrimaryUsed, int? PrimaryMinutes, double? SecondaryUsed, int? SecondaryMinutes);

    private static CodexLimits? ReadLastCodexLimits(FileInfo file)
    {
        CodexLimits? last = null;
        try
        {
            using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (stream.Length > 262144) stream.Seek(-262144, SeekOrigin.End);
            using var reader = new StreamReader(stream);
            string? line;
            while ((line = reader.ReadLine()) is not null)
            {
                if (!line.Contains("rate_limits", StringComparison.Ordinal)) continue;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    if (!TryFindProperty(doc.RootElement, "rate_limits", out var limits)) continue;
                    last = new CodexLimits(
                        ReadDouble(limits, "primary", "used_percent"),
                        ReadInt(limits, "primary", "window_minutes"),
                        ReadDouble(limits, "secondary", "used_percent"),
                        ReadInt(limits, "secondary", "window_minutes"));
                }
                catch { }
            }
        }
        catch { }
        return last;
    }

    private static bool TryFindProperty(JsonElement element, string name, out JsonElement found)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            if (element.TryGetProperty(name, out found)) return true;
            foreach (var prop in element.EnumerateObject())
            {
                if (TryFindProperty(prop.Value, name, out found)) return true;
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                if (TryFindProperty(item, name, out found)) return true;
            }
        }
        found = default;
        return false;
    }

    private static double? ReadDouble(JsonElement parent, string child, string field)
    {
        if (!parent.TryGetProperty(child, out var node) || node.ValueKind != JsonValueKind.Object) return null;
        return node.TryGetProperty(field, out var value) && value.TryGetDouble(out var number) ? number : null;
    }

    private static int? ReadInt(JsonElement parent, string child, string field)
    {
        if (!parent.TryGetProperty(child, out var node) || node.ValueKind != JsonValueKind.Object) return null;
        return node.TryGetProperty(field, out var value) && value.TryGetInt32(out var number) ? number : null;
    }

    private void ScanLocalClaudeFiles()
    {
        try
        {
            var claudeProjectsDir = Path.Combine(Profile(), ".claude", "projects");

            if (!Directory.Exists(claudeProjectsDir)) return;

            var cutoff7d = DateTime.UtcNow.AddDays(-7);

            bool changed = false;

            var files = Directory.EnumerateFiles(claudeProjectsDir, "*.jsonl", SearchOption.AllDirectories)
                .Select(p => new FileInfo(p))
                .Where(fi => fi.LastWriteTimeUtc >= cutoff7d)
                .OrderByDescending(fi => fi.LastWriteTimeUtc)
                .Take(25)
                .ToList();

            foreach (var fi in files)
            {
                EstimateTokensInTranscript(fi, out var branch, out var model, out var lastPrompt, out var cwd);

                if (fi.LastWriteTimeUtc >= DateTime.UtcNow.AddMinutes(-45))
                {
                    var id = Path.GetFileNameWithoutExtension(fi.Name);
                    var project = !string.IsNullOrWhiteSpace(cwd)
                        ? Path.GetFileName(cwd.TrimEnd('\\', '/'))
                        : DecodeClaudeProjectDirName(fi.Directory?.Name ?? "project");

                    var existing = _sessions.GetOrAdd(id, _ => new AgentSession
                    {
                        Id = id,
                        AgentKind = "Claude Code",
                        ProjectName = project
                    });

                    if (existing.PendingPrompt is null && existing.State != AgentSessionState.Working)
                    {
                        existing.ProjectName = project;
                        if (!string.IsNullOrWhiteSpace(branch)) existing.GitBranch = branch;
                        if (!string.IsNullOrWhiteSpace(model)) existing.ModelName = model;
                        if (!string.IsNullOrWhiteSpace(lastPrompt)) existing.LastPrompt = lastPrompt;
                        if (existing.State == AgentSessionState.Finished && existing.CurrentActivity == "Completed" && existing.ProjectName == project)
                            continue;
                        if (existing.State != AgentSessionState.NeedsInput)
                        {
                            existing.State = AgentSessionState.Finished;
                            existing.CurrentActivity = "Completed";
                        }
                        existing.UpdatedAt = fi.LastWriteTime;
                        changed = true;
                    }
                }
            }

            if (changed) SessionsChanged?.Invoke(this, EventArgs.Empty);
        }
        catch { }
    }

    private static long EstimateTokensInTranscript(FileInfo fi, out string branch, out string model, out string lastPrompt, out string cwd)
    {
        branch = "";
        model = "";
        lastPrompt = "";
        cwd = "";
        long tokens = 0;

        try
        {
            using var fs = new FileStream(fi.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (fs.Length > 98304) fs.Seek(-98304, SeekOrigin.End);
            using var sr = new StreamReader(fs);
            string? line;
            while ((line = sr.ReadLine()) is not null)
            {
                if (!line.StartsWith('{')) continue;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    var root = doc.RootElement;
                    if (root.TryGetProperty("gitBranch", out var br) && br.ValueKind == JsonValueKind.String)
                        branch = br.GetString() ?? branch;
                    if (root.TryGetProperty("cwd", out var cwdEl) && cwdEl.ValueKind == JsonValueKind.String)
                        cwd = cwdEl.GetString() ?? cwd;

                    if (root.TryGetProperty("message", out var msg) && msg.ValueKind == JsonValueKind.Object)
                    {
                        if (msg.TryGetProperty("model", out var m) && m.ValueKind == JsonValueKind.String)
                            model = m.GetString() ?? model;
                        if (msg.TryGetProperty("role", out var r) && r.GetString() == "user" &&
                            msg.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.String)
                        {
                            var txt = c.GetString()?.Trim() ?? "";
                            if (!string.IsNullOrEmpty(txt) && !txt.StartsWith('<'))
                                lastPrompt = txt.Length > 100 ? txt[..100] + "…" : txt;
                        }
                        if (msg.TryGetProperty("usage", out var u) && u.ValueKind == JsonValueKind.Object)
                        {
                            if (u.TryGetProperty("input_tokens", out var inp) && inp.TryGetInt64(out var iv)) tokens += iv;
                            if (u.TryGetProperty("output_tokens", out var outp) && outp.TryGetInt64(out var ov)) tokens += ov;
                        }
                    }
                }
                catch { }
            }
        }
        catch { }
        return tokens;
    }

    private static string DecodeClaudeProjectDirName(string dirName)
    {
        var parts = dirName.Split('-', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 0 ? parts[^1] : dirName;
    }

    private static string SummarizeToolInput(string toolName, JsonNode? toolInput)
    {
        if (toolInput is JsonObject obj)
        {
            if (obj["command"]?.GetValue<string>() is string cmd) return $"{toolName}: {cmd}";
            if (obj["file_path"]?.GetValue<string>() is string fp) return $"{toolName}: {Path.GetFileName(fp)}";
            if (obj["path"]?.GetValue<string>() is string p) return $"{toolName}: {Path.GetFileName(p)}";
            if (obj["pattern"]?.GetValue<string>() is string pat) return $"{toolName}: {pat}";
        }
        return toolName;
    }

    private static string TryDetectGitBranch(string cwd)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(cwd)) return "";
            var head = Path.Combine(cwd, ".git", "HEAD");
            if (!File.Exists(head)) return "";
            var text = File.ReadAllText(head).Trim();
            const string prefix = "ref: refs/heads/";
            return text.StartsWith(prefix) ? text[prefix.Length..] : text[..Math.Min(7, text.Length)];
        }
        catch { return ""; }
    }

    private string Profile() =>
        string.IsNullOrWhiteSpace(_userProfileOverride)
            ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            : _userProfileOverride;

    private string CodexHooksPath => Path.Combine(Profile(), ".codex", "hooks.json");
    private string AntigravityHooksPath => Path.Combine(Profile(), ".gemini", "config", "hooks.json");
    private string CursorHooksPath => Path.Combine(Profile(), ".cursor", "hooks.json");

    private static bool FileContains(string path, string marker)
    {
        try
        {
            return File.Exists(path) && File.ReadAllText(path).Contains(marker, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    private string WriteAgentHookScript(CodingAgent agent)
    {
        var hooksDir = Path.Combine(_settings.DataDirectory, "hooks");
        Directory.CreateDirectory(hooksDir);
        var marker = agent switch
        {
            CodingAgent.Codex => "atoll-codex-hook",
            CodingAgent.Antigravity => "atoll-antigravity-hook",
            CodingAgent.Cursor => "atoll-cursor-hook",
            _ => "atoll-agent-hook"
        };
        var scriptPath = Path.Combine(hooksDir, marker + ".ps1");
        var port = _settings.Current.LocalHookPort;
        File.WriteAllText(scriptPath, $$"""
            param([string]$Agent = "Cursor", [string]$EventName = "activity")
            $raw = [Console]::In.ReadToEnd()
            $obj = $null
            try { if ($raw) { $obj = $raw | ConvertFrom-Json } } catch {}
            $command = $EventName
            if ($obj -and $obj.command) { $command = [string]$obj.command }
            elseif ($obj -and $obj.tool_input -and $obj.tool_input.command) { $command = [string]$obj.tool_input.command }
            elseif ($obj -and $obj.prompt) { $command = [string]$obj.prompt }
            $cwd = ""
            if ($obj -and $obj.cwd) { $cwd = [string]$obj.cwd }
            $project = if ($cwd) { Split-Path $cwd -Leaf } else { $Agent }
            $needs = $EventName -match 'Permission'
            $state = if ($needs) { 'needs_input' } elseif ($EventName -match 'Stop|stop') { 'finished' } else { 'working' }
            $bodyObj = @{
                agent = $Agent
                sessionId = "$Agent-$project"
                project = $project
                state = $state
                activity = $command
            }
            if ($needs) { $bodyObj.pendingPrompt = @{ tool = $EventName; summary = $command; kind = 'permission' } }
            $body = $bodyObj | ConvertTo-Json -Depth 6 -Compress
            $wait = if ($needs) { 'true' } else { 'false' }
            $uri = "http://127.0.0.1:{{port}}/api/agent/event?wait=$wait"
            try {
                $timeout = if ($needs) { 120 } else { 3 }
                $resp = Invoke-RestMethod -Uri $uri -Method Post -ContentType 'application/json' -Body $body -TimeoutSec $timeout
            } catch { exit 0 }
            $decision = if ($resp -and $resp.decision) { [string]$resp.decision } else { 'allow' }
            if ($Agent -eq 'Cursor') {
                if ($decision -eq 'deny') { '{"permission":"deny"}' } else { '{"permission":"allow"}' }
                exit 0
            }
            if ($decision -eq 'deny') { exit 2 }
            exit 0
            """);
        return $"powershell.exe -NoProfile -ExecutionPolicy Bypass -File \"{scriptPath}\" -Agent {CodingAgents.Display(agent).Replace(" ", "")} -EventName";
    }

    private void MergeCodexHooks(string commandPrefix)
    {
        var path = CodexHooksPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var root = ReadObject(path);
        var hooks = root["hooks"] as JsonObject ?? new JsonObject();
        root["hooks"] = hooks;
        AddCommandGroup(hooks, "PreToolUse", commandPrefix + " PreToolUse", "atoll-codex-hook", 120);
        AddCommandGroup(hooks, "PermissionRequest", commandPrefix + " PermissionRequest", "atoll-codex-hook", 120);
        AddCommandGroup(hooks, "Stop", commandPrefix + " Stop", "atoll-codex-hook", 8);
        File.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    private void MergeAntigravityHooks(string commandPrefix)
    {
        var path = AntigravityHooksPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var root = ReadObject(path);
        var group = root["atoll"] as JsonObject ?? new JsonObject();
        root["atoll"] = group;
        AddCommandGroup(group, "PreToolUse", commandPrefix + " PreToolUse", "atoll-antigravity-hook", 120, "run_command");
        var stop = group["Stop"] as JsonArray ?? new JsonArray();
        group["Stop"] = stop;
        RemoveAtollEntries(stop, "atoll-antigravity-hook");
        stop.Add(new JsonObject
        {
            ["type"] = "command",
            ["command"] = commandPrefix + " Stop",
            ["timeout"] = 8
        });
        File.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    private void MergeCursorHooks(string commandPrefix)
    {
        var path = CursorHooksPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var root = ReadObject(path);
        if (root["version"] is null) root["version"] = 1;
        var hooks = root["hooks"] as JsonObject ?? new JsonObject();
        root["hooks"] = hooks;
        AddFlatCommand(hooks, "beforeShellExecution", commandPrefix + " beforeShellExecution", "atoll-cursor-hook", 120);
        AddFlatCommand(hooks, "stop", commandPrefix + " stop", "atoll-cursor-hook", 8);
        File.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    private static void AddCommandGroup(JsonObject parent, string eventName, string command, string marker, int timeout, string matcher = "*")
    {
        var arr = parent[eventName] as JsonArray ?? new JsonArray();
        parent[eventName] = arr;
        RemoveAtollEntries(arr, marker);
        arr.Add(new JsonObject
        {
            ["matcher"] = matcher,
            ["hooks"] = new JsonArray
            {
                new JsonObject
                {
                    ["type"] = "command",
                    ["command"] = command,
                    ["timeout"] = timeout
                }
            }
        });
    }

    private static void AddFlatCommand(JsonObject hooks, string eventName, string command, string marker, int timeout)
    {
        var arr = hooks[eventName] as JsonArray ?? new JsonArray();
        hooks[eventName] = arr;
        RemoveAtollEntries(arr, marker);
        arr.Add(new JsonObject
        {
            ["command"] = command,
            ["timeout"] = timeout
        });
    }

    private string ClaudeSettingsPath() =>
        Path.Combine(Profile(), ".claude", "settings.json");

    private void DeleteHookScript(CodingAgent agent)
    {
        var marker = agent switch
        {
            CodingAgent.ClaudeCode => "atoll-claude-hook",
            CodingAgent.Codex => "atoll-codex-hook",
            CodingAgent.Antigravity => "atoll-antigravity-hook",
            CodingAgent.Cursor => "atoll-cursor-hook",
            _ => null
        };
        if (marker is null) return;
        try
        {
            var scriptPath = Path.Combine(_settings.DataDirectory, "hooks", marker + ".ps1");
            if (File.Exists(scriptPath)) File.Delete(scriptPath);
        }
        catch { }
    }

    private void ClearAgentSessions(CodingAgent agent)
    {
        foreach (var kv in _sessions.ToArray())
        {
            if (kv.Value.IsSyntheticDemo || !MatchesAgent(kv.Value.AgentKind, agent))
                continue;
            if (_sessions.TryRemove(kv.Key, out var removed) && removed.PendingPrompt is { } pending)
            {
                if (_pendingDecisions.TryRemove(pending.RequestId, out var tcs))
                    tcs.TrySetResult(new AgentDecision("deny", "Integration removed"));
            }
        }
    }

    private static bool MatchesAgent(string? agentKind, CodingAgent agent)
    {
        if (string.IsNullOrWhiteSpace(agentKind)) return false;
        var display = CodingAgents.Display(agent);
        var compact = display.Replace(" ", "");
        return string.Equals(agentKind, display, StringComparison.OrdinalIgnoreCase)
            || string.Equals(agentKind, CodingAgents.Short(agent), StringComparison.OrdinalIgnoreCase)
            || string.Equals(agentKind, compact, StringComparison.OrdinalIgnoreCase);
    }

    private static void StripHookFile(string path, string marker)
    {
        if (!File.Exists(path)) return;
        JsonObject root;
        try
        {
            if (JsonNode.Parse(File.ReadAllText(path)) is not JsonObject parsed)
                throw new InvalidOperationException("Hook file is not a JSON object.");
            root = parsed;
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            throw new InvalidOperationException("Could not read the hook file.", ex);
        }

        StripMarker(root, marker);
        File.WriteAllText(path, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    private static void StripMarker(JsonNode? node, string marker)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var prop in obj.ToList())
                    StripMarker(prop.Value, marker);
                break;
            case JsonArray arr:
                RemoveAtollEntries(arr, marker);
                foreach (var item in arr.ToList())
                    StripMarker(item, marker);
                break;
            case null:
                break;
            default:
                break;
        }
    }

    private static void RemoveAtollEntries(JsonArray arr, string marker)
    {
        for (var i = arr.Count - 1; i >= 0; i--)
        {
            var json = arr[i]?.ToJsonString() ?? "";
            if (json.Contains(marker, StringComparison.OrdinalIgnoreCase) ||
                json.Contains("atoll-agent-hook", StringComparison.OrdinalIgnoreCase))
            {
                arr.RemoveAt(i);
            }
        }
    }

    private static JsonObject ReadObject(string path)
    {
        try
        {
            if (File.Exists(path))
                return JsonNode.Parse(File.ReadAllText(path))?.AsObject() ?? new JsonObject();
        }
        catch { }
        return new JsonObject();
    }

    private void ScanRecentFiles(string root, string pattern, string agentKind, string idPrefix)
    {
        try
        {
            if (!Directory.Exists(root)) return;
            var cutoff = DateTime.UtcNow.AddMinutes(-90);
            var files = Directory.EnumerateFiles(root, pattern, SearchOption.AllDirectories)
                .Select(p => new FileInfo(p))
                .Where(fi => fi.LastWriteTimeUtc >= cutoff)
                .OrderByDescending(fi => fi.LastWriteTimeUtc)
                .Take(8);
            var changed = false;
            foreach (var fi in files)
            {
                var id = idPrefix + ":" + Path.GetFileNameWithoutExtension(fi.Name);
                var rawDir = fi.Directory?.Name;
                var project = string.IsNullOrWhiteSpace(rawDir) ||
                              string.Equals(rawDir, "conversations", StringComparison.OrdinalIgnoreCase) ||
                              string.Equals(rawDir, "sessions", StringComparison.OrdinalIgnoreCase) ||
                              string.Equals(rawDir, "projects", StringComparison.OrdinalIgnoreCase)
                    ? "Local session"
                    : rawDir;
                var session = _sessions.GetOrAdd(id, _ => new AgentSession
                {
                    Id = id,
                    AgentKind = agentKind,
                    ProjectName = project,
                    State = AgentSessionState.Finished,
                    CurrentActivity = "Recent"
                });
                if (session.PendingPrompt is not null || session.State == AgentSessionState.Working) continue;
                const AgentSessionState nextState = AgentSessionState.Finished;
                const string nextActivity = "Recent";
                if (session.AgentKind == agentKind && session.ProjectName == project &&
                    session.State == nextState && session.CurrentActivity == nextActivity &&
                    session.UpdatedAt == fi.LastWriteTime)
                    continue;
                session.AgentKind = agentKind;
                session.ProjectName = project;
                session.State = nextState;
                session.CurrentActivity = nextActivity;
                session.UpdatedAt = fi.LastWriteTime;
                changed = true;
            }
            if (changed) SessionsChanged?.Invoke(this, EventArgs.Empty);
        }
        catch { }
    }

    public void Dispose()
    {
        _scanTimer.Stop();
        foreach (var kv in _pendingDecisions)
            kv.Value.TrySetCanceled();
    }
}
