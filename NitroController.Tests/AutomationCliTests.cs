using System.Text.Json;
using NitroController.Core.Automation;
using NitroController.Core.Services;

namespace NitroController.Tests;

[TestClass]
public sealed class AutomationCliTests
{
    // ── AutomationRuleEngine Tests ───────────────────────────────────────────

    [TestMethod]
    public void AutomationRule_JsonRoundTrip_PreservesAllFields()
    {
        AutomationRule original = new()
        {
            Name = "Night Quiet",
            Enabled = true,
            Trigger = AutomationTriggerType.TimeWindow,
            TriggerParameter = "22:00-07:00",
            Action = AutomationActionType.SetPowerMode,
            ActionParameter = "Silent",
            Priority = 10
        };

        string json = JsonSerializer.Serialize(original);
        AutomationRule? deserialized = JsonSerializer.Deserialize<AutomationRule>(json);

        Assert.IsNotNull(deserialized);
        Assert.AreEqual(original.Id, deserialized.Id);
        Assert.AreEqual(original.Name, deserialized.Name);
        Assert.AreEqual(original.Enabled, deserialized.Enabled);
        Assert.AreEqual(original.Trigger, deserialized.Trigger);
        Assert.AreEqual(original.TriggerParameter, deserialized.TriggerParameter);
        Assert.AreEqual(original.Action, deserialized.Action);
        Assert.AreEqual(original.ActionParameter, deserialized.ActionParameter);
        Assert.AreEqual(original.Priority, deserialized.Priority);
    }

    [TestMethod]
    public void MatchesTrigger_AcConnectedAndBatteryPower_MatchPowerState()
    {
        AutomationRule acRule = new() { Trigger = AutomationTriggerType.AcConnected };
        AutomationRule batRule = new() { Trigger = AutomationTriggerType.BatteryPower };

        AutomationContext acContext = new(true, false, new TimeOnly(12, 0), []);
        AutomationContext batContext = new(false, false, new TimeOnly(12, 0), []);

        Assert.IsTrue(AutomationRuleEngine.MatchesTrigger(acRule, acContext));
        Assert.IsFalse(AutomationRuleEngine.MatchesTrigger(batRule, acContext));

        Assert.IsFalse(AutomationRuleEngine.MatchesTrigger(acRule, batContext));
        Assert.IsTrue(AutomationRuleEngine.MatchesTrigger(batRule, batContext));
    }

    [TestMethod]
    public void MatchesTrigger_ExternalMonitorConnected_MatchesDisplayState()
    {
        AutomationRule rule = new() { Trigger = AutomationTriggerType.ExternalMonitorConnected };

        Assert.IsTrue(AutomationRuleEngine.MatchesTrigger(rule, new(true, true, new TimeOnly(12, 0), [])));
        Assert.IsFalse(AutomationRuleEngine.MatchesTrigger(rule, new(true, false, new TimeOnly(12, 0), [])));
    }

    [TestMethod]
    public void MatchesTrigger_TimeWindow_DaytimeAndOvernightWrap()
    {
        AutomationRule daytime = new()
        {
            Trigger = AutomationTriggerType.TimeWindow,
            TriggerParameter = "09:00-17:00"
        };

        Assert.IsTrue(AutomationRuleEngine.MatchesTrigger(daytime, new(true, false, new TimeOnly(9, 0), [])));
        Assert.IsTrue(AutomationRuleEngine.MatchesTrigger(daytime, new(true, false, new TimeOnly(13, 30), [])));
        Assert.IsFalse(AutomationRuleEngine.MatchesTrigger(daytime, new(true, false, new TimeOnly(17, 0), [])));
        Assert.IsFalse(AutomationRuleEngine.MatchesTrigger(daytime, new(true, false, new TimeOnly(8, 59), [])));

        AutomationRule overnight = new()
        {
            Trigger = AutomationTriggerType.TimeWindow,
            TriggerParameter = "22:00-07:00"
        };

        Assert.IsTrue(AutomationRuleEngine.MatchesTrigger(overnight, new(true, false, new TimeOnly(22, 0), [])));
        Assert.IsTrue(AutomationRuleEngine.MatchesTrigger(overnight, new(true, false, new TimeOnly(23, 45), [])));
        Assert.IsTrue(AutomationRuleEngine.MatchesTrigger(overnight, new(true, false, new TimeOnly(0, 0), [])));
        Assert.IsTrue(AutomationRuleEngine.MatchesTrigger(overnight, new(true, false, new TimeOnly(6, 59), [])));
        Assert.IsFalse(AutomationRuleEngine.MatchesTrigger(overnight, new(true, false, new TimeOnly(7, 0), [])));
        Assert.IsFalse(AutomationRuleEngine.MatchesTrigger(overnight, new(true, false, new TimeOnly(15, 0), [])));

        AutomationRule malformed = new()
        {
            Trigger = AutomationTriggerType.TimeWindow,
            TriggerParameter = "not-a-window"
        };
        Assert.IsFalse(AutomationRuleEngine.MatchesTrigger(malformed, new(true, false, new TimeOnly(12, 0), [])));
    }

    [TestMethod]
    public void MatchesTrigger_ProcessRunning_CaseInsensitiveAndExeOptional()
    {
        AutomationRule withoutExe = new()
        {
            Trigger = AutomationTriggerType.ProcessRunning,
            TriggerParameter = "obs64"
        };
        AutomationRule withExe = new()
        {
            Trigger = AutomationTriggerType.ProcessRunning,
            TriggerParameter = "OBS64.EXE"
        };

        AutomationContext runningWithExe = new(true, false, new TimeOnly(12, 0), ["notepad.exe", "Obs64.exe"]);
        AutomationContext runningWithoutExe = new(true, false, new TimeOnly(12, 0), ["notepad", "obs64"]);
        AutomationContext notRunning = new(true, false, new TimeOnly(12, 0), ["notepad.exe"]);

        Assert.IsTrue(AutomationRuleEngine.MatchesTrigger(withoutExe, runningWithExe));
        Assert.IsTrue(AutomationRuleEngine.MatchesTrigger(withoutExe, runningWithoutExe));
        Assert.IsTrue(AutomationRuleEngine.MatchesTrigger(withExe, runningWithExe));
        Assert.IsTrue(AutomationRuleEngine.MatchesTrigger(withExe, runningWithoutExe));
        Assert.IsFalse(AutomationRuleEngine.MatchesTrigger(withoutExe, notRunning));
        Assert.IsFalse(AutomationRuleEngine.MatchesTrigger(withExe, notRunning));
    }

    [TestMethod]
    public void Evaluate_EdgeTriggeredDedup_ForceReevaluate_AndResetState()
    {
        AutomationRuleEngine engine = new();
        AutomationRule acRule = new()
        {
            Name = "AC Turbo",
            Trigger = AutomationTriggerType.AcConnected,
            Action = AutomationActionType.SetPowerMode,
            ActionParameter = "Turbo"
        };
        AutomationRule disabledRule = new()
        {
            Name = "Disabled",
            Enabled = false,
            Trigger = AutomationTriggerType.AcConnected,
            Action = AutomationActionType.SetRgbEnabled,
            ActionParameter = "false"
        };

        AutomationContext acContext = new(true, false, new TimeOnly(12, 0), []);
        AutomationContext batContext = new(false, false, new TimeOnly(12, 0), []);

        // First evaluation triggers active enabled rule only
        IReadOnlyList<AutomationRule> first = engine.Evaluate([acRule, disabledRule], acContext);
        Assert.HasCount(1, first);
        Assert.AreEqual(acRule.Id, first[0].Id);

        // Second evaluation with same state does not re-fire
        IReadOnlyList<AutomationRule> second = engine.Evaluate([acRule, disabledRule], acContext);
        Assert.IsEmpty(second);

        // forceReevaluate fires even when already active
        IReadOnlyList<AutomationRule> forced = engine.Evaluate([acRule, disabledRule], acContext, forceReevaluate: true);
        Assert.HasCount(1, forced);
        Assert.AreEqual(acRule.Id, forced[0].Id);

        // Leaving active state then re-entering fires again
        Assert.IsEmpty(engine.Evaluate([acRule], batContext));
        IReadOnlyList<AutomationRule> reentered = engine.Evaluate([acRule], acContext);
        Assert.HasCount(1, reentered);

        // ResetState clears tracking so next tick fires again
        engine.ResetState();
        IReadOnlyList<AutomationRule> afterReset = engine.Evaluate([acRule], acContext);
        Assert.HasCount(1, afterReset);
    }

    [TestMethod]
    public void Evaluate_OrdersByPriorityDescendingThenInputOrder()
    {
        AutomationRuleEngine engine = new();
        AutomationRule lowFirst = new() { Name = "Low1", Priority = 1, Trigger = AutomationTriggerType.AcConnected };
        AutomationRule high = new() { Name = "High", Priority = 10, Trigger = AutomationTriggerType.AcConnected };
        AutomationRule midA = new() { Name = "MidA", Priority = 5, Trigger = AutomationTriggerType.AcConnected };
        AutomationRule midB = new() { Name = "MidB", Priority = 5, Trigger = AutomationTriggerType.AcConnected };

        AutomationContext acContext = new(true, false, new TimeOnly(12, 0), []);
        IReadOnlyList<AutomationRule> result = engine.Evaluate([lowFirst, high, midA, midB], acContext);

        Assert.HasCount(4, result);
        Assert.AreEqual("High", result[0].Name);
        Assert.AreEqual("MidA", result[1].Name);
        Assert.AreEqual("MidB", result[2].Name);
        Assert.AreEqual("Low1", result[3].Name);
    }

    [TestMethod]
    public void HigherPriority_WinsForTheSameSetting_AlsoWhenTheOtherRuleStartsLater()
    {
        AutomationRule game = new() { Name = "Game", Priority = 10, Trigger = AutomationTriggerType.ProcessRunning, TriggerParameter = "game", Action = AutomationActionType.SetPowerMode, ActionParameter = "performance" };
        AutomationRule night = new() { Name = "Night", Priority = 1, Trigger = AutomationTriggerType.TimeWindow, TriggerParameter = "22:00-07:00", Action = AutomationActionType.SetPowerMode, ActionParameter = "quiet" };
        AutomationRule light = new() { Name = "Light", Priority = 0, Trigger = AutomationTriggerType.TimeWindow, TriggerParameter = "22:00-07:00", Action = AutomationActionType.SetRgbEnabled, ActionParameter = "off" };
        AutomationRule[] rules = [night, game, light];
        AutomationRuleEngine engine = new();

        string[] Applied(TimeOnly time, params string[] running)
        {
            AutomationContext context = new(true, false, time, running);
            return [.. AutomationRuleEngine.WithoutOverruled(engine.Evaluate(rules, context), rules, context).Select(r => r.Name)];
        }

        CollectionAssert.AreEqual(new[] { "Game" }, Applied(new TimeOnly(21, 0), "game"));
        CollectionAssert.AreEqual(new[] { "Light" }, Applied(new TimeOnly(23, 0), "game"), "The running game keeps its mode.");
        engine.ResetState();
        CollectionAssert.AreEqual(new[] { "Night", "Light" }, Applied(new TimeOnly(23, 0)));
    }

    [TestMethod]
    public void PowerModeRules_RunBeforeFanRules_WhateverTheirPriority()
    {
        AutomationRule fans = new() { Name = "Fans", Priority = 10, Trigger = AutomationTriggerType.AcConnected, Action = AutomationActionType.SetFanMode, ActionParameter = "Max" };
        AutomationRule mode = new() { Name = "Mode", Priority = 1, Trigger = AutomationTriggerType.AcConnected, Action = AutomationActionType.SetPowerMode, ActionParameter = "turbo" };
        AutomationRule[] rules = [fans, mode];
        AutomationContext context = new(true, false, new TimeOnly(12, 0), []);

        var order = AutomationRuleEngine.WithoutOverruled(new AutomationRuleEngine().Evaluate(rules, context), rules, context);

        CollectionAssert.AreEqual(new[] { "Mode", "Fans" }, order.Select(r => r.Name).ToArray());
    }

    // ── CliCommandParser Tests ───────────────────────────────────────────────

    [TestMethod]
    public void CliCommandParser_IgnoresNormalGuiAndStartupArgs()
    {
        Assert.IsFalse(CliCommandParser.TryParse([], out CliCommand emptyCmd));
        Assert.AreEqual(CliCommandKind.None, emptyCmd.Kind);

        Assert.IsFalse(CliCommandParser.TryParse(["--minimized"], out CliCommand minCmd));
        Assert.AreEqual(CliCommandKind.None, minCmd.Kind);

        Assert.IsFalse(CliCommandParser.TryParse(["--startup", "--minimized"], out CliCommand startupCmd));
        Assert.AreEqual(CliCommandKind.None, startupCmd.Kind);
    }

    [TestMethod]
    public void CliCommandParser_ParsesValidFlagsAndValues()
    {
        Assert.IsTrue(CliCommandParser.TryParse(["--mode", "turbo"], out CliCommand turbo));
        Assert.AreEqual(CliCommandKind.SetMode, turbo.Kind);
        Assert.AreEqual("Turbo", turbo.Value);

        Assert.IsTrue(CliCommandParser.TryParse(["--mode=quiet"], out CliCommand quiet));
        Assert.AreEqual(CliCommandKind.SetMode, quiet.Kind);
        Assert.AreEqual("Silent", quiet.Value);

        Assert.IsTrue(CliCommandParser.TryParse(["--mode", "eco"], out CliCommand eco));
        Assert.AreEqual(CliCommandKind.SetMode, eco.Kind);
        Assert.AreEqual("Eco", eco.Value);

        Assert.IsTrue(CliCommandParser.TryParse(["--fan", "max"], out CliCommand fan));
        Assert.AreEqual(CliCommandKind.SetFan, fan.Kind);
        Assert.AreEqual("Max", fan.Value);

        Assert.IsTrue(CliCommandParser.TryParse(["--rgb", "off"], out CliCommand rgb));
        Assert.AreEqual(CliCommandKind.SetRgb, rgb.Kind);
        Assert.AreEqual("off", rgb.Value);

        Assert.IsTrue(CliCommandParser.TryParse(["--brightness", "75"], out CliCommand bright));
        Assert.AreEqual(CliCommandKind.SetBrightness, bright.Kind);
        Assert.AreEqual("75", bright.Value);

        Assert.IsTrue(CliCommandParser.TryParse(["--status"], out CliCommand status));
        Assert.AreEqual(CliCommandKind.Status, status.Kind);

        foreach (string helpFlag in new[] { "--help", "-h", "/?" })
        {
            Assert.IsTrue(CliCommandParser.TryParse([helpFlag], out CliCommand help));
            Assert.AreEqual(CliCommandKind.Help, help.Kind);
        }

        string helpText = CliCommandParser.GetHelpText();
        Assert.IsTrue(helpText.Contains("--mode", StringComparison.Ordinal));
        Assert.IsTrue(helpText.Contains("--status", StringComparison.Ordinal));
    }

    [TestMethod]
    public void CliCommandParser_RejectsInvalidAndMissingValues()
    {
        string[][] invalidCases =
        [
            ["--mode"],
            ["--mode", "overdrive"],
            ["--fan", "jet"],
            ["--rgb", "blink"],
            ["--brightness", "101"],
            ["--brightness", "-5"],
            ["--brightness", "abc"]
        ];

        foreach (string[] args in invalidCases)
        {
            Assert.IsTrue(CliCommandParser.TryParse(args, out CliCommand cmd), $"Expected TryParse=true for: {string.Join(' ', args)}");
            Assert.AreEqual(CliCommandKind.Invalid, cmd.Kind, $"Expected Invalid for: {string.Join(' ', args)}");
            Assert.IsFalse(string.IsNullOrWhiteSpace(cmd.Error));
        }
    }

    [TestMethod]
    public void CliCommandParser_SerializeAndDeserialize_RoundTrip()
    {
        CliCommand[] commands =
        [
            new(CliCommandKind.Status),
            new(CliCommandKind.Help),
            new(CliCommandKind.SetMode, "Turbo"),
            new(CliCommandKind.SetFan, "Custom"),
            new(CliCommandKind.SetRgb, "on"),
            new(CliCommandKind.SetBrightness, "50")
        ];

        Assert.AreEqual("SET_MODE:Turbo", CliCommandParser.Serialize(commands[2]));

        foreach (CliCommand original in commands)
        {
            string wire = CliCommandParser.Serialize(original);
            CliCommand parsed = CliCommandParser.Deserialize(wire);
            Assert.AreEqual(original.Kind, parsed.Kind);
            Assert.AreEqual(original.Value, parsed.Value);
            Assert.IsNull(parsed.Error);
        }

        CliCommand unknown = CliCommandParser.Deserialize("UNKNOWN_OP:123");
        Assert.AreEqual(CliCommandKind.Invalid, unknown.Kind);
    }

    [TestMethod]
    public void CliCommandParser_ParsesCombinedOptionsInOrder()
    {
        Assert.IsTrue(CliCommandParser.TryParseAll(["--mode", "turbo", "--fan=max", "--battery-limit", "80"], out var commands));
        CollectionAssert.AreEqual(
            new[]
            {
                new CliCommand(CliCommandKind.SetMode, "Turbo"),
                new CliCommand(CliCommandKind.SetFan, "Max"),
                new CliCommand(CliCommandKind.SetBatteryLimit, "80")
            },
            commands.ToArray());

        Assert.AreEqual(commands[2], CliCommandParser.Deserialize(CliCommandParser.Serialize(commands[2])));
        Assert.IsTrue(CliCommandParser.TryParse(["--battery-limit", "55"], out var invalid));
        Assert.AreEqual(CliCommandKind.Invalid, invalid.Kind);
        Assert.IsFalse(CliCommandParser.TryParseAll(["--minimized"], out _));
    }

    // ── CliCommandRunner Tests ───────────────────────────────────────────────

    private static (int ExitCode, string Output, List<string> Calls) RunCli(
        bool appRunning, string[] args, bool connects = true, string? failing = null)
    {
        List<string> calls = [];
        CliCommandParser.TryParseAll(args, out var commands);
        string Reply(string route, CliCommand cmd)
        {
            calls.Add($"{route}:{cmd.Kind}={cmd.Value}");
            return cmd.Value == failing && failing is not null ? "ERROR: rejected" : "OK";
        }
        var (exitCode, output) = CliCommandRunner.Run(
            commands,
            appRunning,
            cmd => connects ? (true, Reply("ipc", cmd)) : (false, string.Empty),
            cmd => Reply("direct", cmd));
        return (exitCode, output, calls);
    }

    [TestMethod]
    public void CliCommandRunner_AppNotRunning_AppliesEveryOptionDirectly()
    {
        var run = RunCli(appRunning: false, ["--mode", "turbo", "--fan", "auto", "--battery-limit", "80"]);

        Assert.AreEqual(0, run.ExitCode);
        CollectionAssert.AreEqual(
            new[] { "direct:SetMode=Turbo", "direct:SetFan=Auto", "direct:SetBatteryLimit=80" }, run.Calls);
    }

    [TestMethod]
    public void CliCommandRunner_AppRunning_NeverTouchesHardwareDirectly()
    {
        var ok = RunCli(appRunning: true, ["--mode", "turbo", "--battery-limit", "100"]);
        Assert.AreEqual(0, ok.ExitCode);
        CollectionAssert.AreEqual(new[] { "ipc:SetMode=Turbo", "ipc:SetBatteryLimit=100" }, ok.Calls);

        var unreachable = RunCli(appRunning: true, ["--mode", "turbo"], connects: false);
        Assert.AreEqual(2, unreachable.ExitCode);
        Assert.IsEmpty(unreachable.Calls);
    }

    [TestMethod]
    public void CliCommandRunner_RejectsBeforeApplyingAnything_AndReportsFailures()
    {
        var needsApp = RunCli(appRunning: false, ["--mode", "turbo", "--fan", "custom"]);
        Assert.AreEqual(2, needsApp.ExitCode);
        Assert.IsEmpty(needsApp.Calls);

        var typo = RunCli(appRunning: false, ["--mode", "turbo", "--battery-limit", "55"]);
        Assert.AreEqual(1, typo.ExitCode);
        Assert.IsEmpty(typo.Calls);

        var rejected = RunCli(appRunning: false, ["--mode", "turbo", "--fan", "max"], failing: "Turbo");
        Assert.AreEqual(1, rejected.ExitCode);
        Assert.HasCount(2, rejected.Calls);
    }

    // ── CliIpcService Live Named Pipe Tests ──────────────────────────────────

    [TestMethod]
    public async Task CliIpcService_LiveNamedPipe_RoundTripAndNoServerFallback()
    {
        string pipeName = $"NitroController_CLI_Test_{Guid.NewGuid():N}";

        // Before server starts, SendCommandAsync should return Connected = false
        (bool connectedBefore, string responseBefore) = await CliIpcService.SendCommandAsync(
            new CliCommand(CliCommandKind.Status),
            pipeName,
            timeoutMs: 250);

        Assert.IsFalse(connectedBefore);
        Assert.AreEqual(string.Empty, responseBefore);

        using CliIpcService ipc = new(pipeName);
        CliCommand? lastReceived = null;

        ipc.StartServer(cmd =>
        {
            lastReceived = cmd;
            return Task.FromResult(cmd.Kind switch
            {
                CliCommandKind.SetMode => $"OK:Mode={cmd.Value}",
                CliCommandKind.Status => "Mode=Turbo\nFan=Auto",
                _ => "OK"
            });
        });

        // Give the background accept loop a moment to open the pipe instance
        await Task.Delay(50);

        (bool connected1, string response1) = await CliIpcService.SendCommandAsync(
            new CliCommand(CliCommandKind.SetMode, "Turbo"),
            pipeName,
            timeoutMs: 2000);

        Assert.IsTrue(connected1);
        Assert.AreEqual("OK:Mode=Turbo", response1);
        Assert.IsNotNull(lastReceived);
        Assert.AreEqual(CliCommandKind.SetMode, lastReceived.Kind);
        Assert.AreEqual("Turbo", lastReceived.Value);

        // Verify second consecutive request (multi-line response) works on same server loop
        (bool connected2, string response2) = await CliIpcService.SendCommandAsync(
            new CliCommand(CliCommandKind.Status),
            pipeName,
            timeoutMs: 2000);

        Assert.IsTrue(connected2);
        Assert.AreEqual("Mode=Turbo\nFan=Auto", response2);
    }
}
