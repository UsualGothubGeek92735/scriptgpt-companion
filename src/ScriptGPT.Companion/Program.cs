using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ScriptGPT.Companion;

public static partial class Program
{
    private static readonly string[] MenuKeys =
    {
        "1", "2", "3", "4", "5", "6", "7", "8", "9",
        "10", "11", "12", "13", "14", "15", "16",
        "17", "18", "19", "20",
        "21", "22", "23",
        "24", "25", "26", "27", "28", "29", "38",
        "30", "31", "36", "37",
        "32", "33", "34", "35",
        "0", "x",
    };

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(1.5) };

    public static int Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
        }
        catch (Exception)
        {
            // Redirected consoles may refuse the change.
        }
        try
        {
            Console.Title = "ScriptGPT Companion";
        }
        catch (Exception)
        {
            // Not supported on every platform.
        }

        try
        {
            return Run(args);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("error: " + ex.Message);
            return 1;
        }
    }

    private static int Run(string[] args)
    {
        var options = new Options();
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--show":
                    options.Show = true;
                    break;
                case "--path":
                    options.ShowPath = true;
                    break;
                case "--reset":
                    options.Reset = true;
                    break;
                case "--profile":
                    options.Profile = Value(args, ref i, "--profile");
                    break;
                case "--set":
                    options.SetValues.Add(Value(args, ref i, "--set"));
                    break;
                case "--audit":
                    options.Audit = 20;
                    if (i + 1 < args.Length && int.TryParse(args[i + 1], out var auditCount))
                    {
                        options.Audit = Math.Clamp(auditCount, 1, 500);
                        i++;
                    }
                    break;
                case "--gui":
                    options.ForceGui = true;
                    break;
                case "--cli":
                    options.ForceCli = true;
                    break;
                case "--update":
                    options.Update = true;
                    break;
                case "--version":
                    options.ShowVersion = true;
                    break;
                case "--help":
                case "-h":
                    PrintHelp();
                    return 0;
                default:
                    throw new ArgumentException($"unknown option: {args[i]}");
            }
        }

        if (options.ShowVersion)
        {
            Console.WriteLine($"scriptgpt-companion {Updater.CurrentVersion().ToString(3)}");
            return 0;
        }

        if (options.ShowPath)
        {
            Console.WriteLine(PermissionsStore.PermissionsPath);
            return 0;
        }

        if (options.Update)
        {
            var result = Updater.CheckAndInstall(progress: Console.WriteLine);
            Console.WriteLine(result.Message);
            return result.Checked ? 0 : 1;
        }

        if (options.ForceGui || (args.Length == 0 && !options.ForceCli))
        {
            if (TryRunGui())
                return 0;
            if (options.ForceGui)
            {
                Console.Error.WriteLine("The graphical interface is not available on this system.");
                return 1;
            }
        }

        var permissions = PermissionsStore.Load();
        if (options.Reset)
            permissions = PermissionsStore.Preset("standard");
        if (options.Profile is { } profile)
        {
            if (!PermissionsStore.PresetNames().Contains(profile, StringComparer.OrdinalIgnoreCase))
                throw new ArgumentException(
                    $"unknown profile '{profile}'. Choose: {string.Join(", ", PermissionsStore.PresetNames())}");
            permissions = PermissionsStore.Preset(profile);
        }
        foreach (var assignment in options.SetValues)
            PermissionEditing.Apply(permissions, assignment);

        if (options.Show)
        {
            Console.WriteLine(JsonSerializer.Serialize(permissions, PermissionsStore.JsonOptions));
            return 0;
        }
        if (options.Audit is int count)
        {
            ShowAudit(count);
            return 0;
        }
        if (options.Reset || options.Profile is not null || options.SetValues.Count > 0)
        {
            PermissionsStore.Save(permissions);
            Console.WriteLine($"Saved {PermissionsStore.PermissionsPath}");
            Console.WriteLine(permissions.Summary());
            return 0;
        }

        return Menu(permissions);
    }

    private static int Menu(Permissions permissions)
    {
        var model = ReadConfigValue("model") ?? "unknown";
        var ollamaUrl = ReadConfigValue("ollamaUrl") ?? "http://localhost:11434";
        var ollamaUp = CheckOllama(ollamaUrl);
        var dirty = false;
        var selected = 0;

        string? ReadSelection()
        {
            while (true)
            {
                if (!Console.IsOutputRedirected)
                    Console.Clear();
                DrawHeader(permissions, model, ollamaUrl, ollamaUp, dirty);
                DrawMenu(permissions, MenuKeys[selected], showHint: true);
                var info = Console.ReadKey(true);
                switch (info.Key)
                {
                    case ConsoleKey.UpArrow:
                    case ConsoleKey.LeftArrow:
                        selected = (selected - 1 + MenuKeys.Length) % MenuKeys.Length;
                        break;
                    case ConsoleKey.DownArrow:
                    case ConsoleKey.RightArrow:
                        selected = (selected + 1) % MenuKeys.Length;
                        break;
                    case ConsoleKey.Enter:
                        return MenuKeys[selected];
                    case ConsoleKey.Escape:
                        return "x";
                    default:
                        var character = char.ToLowerInvariant(info.KeyChar);
                        if (character == 'a')
                            selected = (selected - 1 + MenuKeys.Length) % MenuKeys.Length;
                        else if (character == 'd')
                            selected = (selected + 1) % MenuKeys.Length;
                        else if (character == 's')
                            return "0";
                        else if (character == 'q')
                            return "x";
                        else if (character == '0')
                            return "0";
                        break;
                }
            }
        }

        while (true)
        {
            string? input;
            if (Console.IsInputRedirected)
            {
                if (!Console.IsOutputRedirected)
                    Console.Clear();
                DrawHeader(permissions, model, ollamaUrl, ollamaUp, dirty);
                DrawMenu(permissions, null, showHint: false);
                ConsoleUi.Write("choice ", ConsoleColor.Cyan);
                ConsoleUi.Write(ConsoleUi.Glyph("❯ ", "> "), ConsoleColor.DarkGray);
                input = Console.ReadLine()?.Trim().ToLowerInvariant();
            }
            else
            {
                input = ReadSelection();
            }
            if (input is null)
                return 1;

            switch (input)
            {
                case "0":
                    PermissionsStore.Save(permissions);
                    Console.WriteLine($"Saved {PermissionsStore.PermissionsPath}");
                    return 0;
                case "x":
                    if (!dirty || Confirm("Discard unsaved changes?"))
                        return 0;
                    break;
                case "1": permissions.ReadOnly = !permissions.ReadOnly; dirty = true; break;
                case "2": permissions.AllowDangerousTools = !permissions.AllowDangerousTools; dirty = true; break;
                case "3": permissions.AutoApproveDangerous = !permissions.AutoApproveDangerous; dirty = true; break;
                case "4": permissions.AllowAdmin = !permissions.AllowAdmin; dirty = true; break;
                case "5": permissions.OfflineMode = !permissions.OfflineMode; dirty = true; break;
                case "6": permissions.Network = !permissions.Network; dirty = true; break;
                case "7": permissions.Ssh = !permissions.Ssh; dirty = true; break;
                case "8": permissions.Browser = !permissions.Browser; dirty = true; break;
                case "9": permissions.Hardware = !permissions.Hardware; dirty = true; break;
                case "10": permissions.AllowedTools = EditList("Allowed tools", permissions.AllowedTools); dirty = true; break;
                case "11": permissions.DeniedTools = EditList("Denied tools", permissions.DeniedTools); dirty = true; break;
                case "12": permissions.ConfirmTools = EditList("Confirm tools", permissions.ConfirmTools); dirty = true; break;
                case "13": permissions.AllowedPaths = EditList("Allowed paths", permissions.AllowedPaths); dirty = true; break;
                case "14": permissions.DeniedPaths = EditList("Denied paths", permissions.DeniedPaths); dirty = true; break;
                case "15": permissions.AllowedSshHosts = EditList("Allowed SSH hosts", permissions.AllowedSshHosts); dirty = true; break;
                case "16": permissions.DeniedCommandPatterns = EditList("Blocked command rules (regex)", permissions.DeniedCommandPatterns); dirty = true; break;
                case "17":
                    ApplyProfile(ref permissions, ref dirty);
                    break;
                case "18":
                    ShowAudit(20);
                    Pause();
                    break;
                case "19":
                    Launch(permissions, ref dirty);
                    break;
                case "20":
                    Console.WriteLine(JsonSerializer.Serialize(permissions, PermissionsStore.JsonOptions));
                    Pause();
                    break;
                case "21":
                {
                    var current = ReadConfigValue("wakeWord") ?? "ScriptGPT";
                    Console.Write($"New wake word [{current}]: ");
                    var entered = Console.ReadLine()?.Trim();
                    if (!string.IsNullOrEmpty(entered))
                    {
                        SetConfigValue("wakeWord", entered);
                        Console.WriteLine($"Wake word saved: {entered}");
                    }
                    Pause();
                    break;
                }
                case "22":
                {
                    var enabled = ReadConfigBool("voiceEnabled", true);
                    SetConfigBool("voiceEnabled", !enabled);
                    Console.WriteLine($"Voice chat {(!enabled ? "turned on" : "turned off")}.");
                    Pause();
                    break;
                }
                case "23":
                {                    var currentVoice = ReadConfigValue("voiceName") ?? "";
                    var scriptgpt = FindOnPath("scriptgpt");
                    if (scriptgpt is not null)
                    {
                        var list = Exec.Capture(scriptgpt, new[] { "voices" }, timeoutMs: 20_000);
                        Console.WriteLine(list.Stdout.Trim());
                        if (list.Stderr.Trim().Length > 0)
                            Console.WriteLine(list.Stderr.Trim());
                    }
                    else
                    {
                        Console.WriteLine("scriptgpt was not found; you can still save a voice name for later.");
                    }

                    Console.Write($"Voice name [{(currentVoice.Length > 0 ? currentVoice : "default")}]: ");
                    var entered = Console.ReadLine()?.Trim();
                    if (!string.IsNullOrEmpty(entered))
                    {
                        SetConfigValue("voiceName", entered);
                        Console.WriteLine($"Voice saved: {entered}");
                    }

                    if (scriptgpt is not null)
                    {
                        Console.WriteLine("Playing an example...");
                        var preview = Exec.Interactive(scriptgpt, new[]
                        {
                            "voice-preview",
                            "Hi, I'm ScriptGPT. This is how my voice sounds.",
                        });
                        if (preview != 0)
                            Console.WriteLine("Preview failed - is a text-to-speech engine installed? Run `scriptgpt voice-setup`.");
                    }
                    Pause();
                    break;
                }
                case "24":
                {
                    var current = ReadConfigValue("model") ?? "";
                    Console.Write($"Model [{current}]: ");
                    var entered = Console.ReadLine()?.Trim();
                    if (!string.IsNullOrEmpty(entered))
                    {
                        SetConfigValue("model", entered);
                        model = entered;
                        Console.WriteLine($"Model saved: {entered}");
                    }
                    Pause();
                    break;
                }
                case "25":
                {
                    var current = ReadConfigValue("ollamaUrl") ?? "http://localhost:11434";
                    Console.Write($"Ollama URL [{current}]: ");
                    var entered = Console.ReadLine()?.Trim();
                    if (!string.IsNullOrEmpty(entered))
                    {
                        SetConfigValue("ollamaUrl", entered);
                        ollamaUrl = entered;
                        ollamaUp = CheckOllama(ollamaUrl);
                        Console.WriteLine($"Ollama URL saved: {entered}");
                    }
                    Pause();
                    break;
                }
                case "26":
                {
                    var current = ReadConfigValue("temperature") ?? "0.2";
                    Console.Write($"Temperature 0-2 [{current}]: ");
                    var entered = Console.ReadLine()?.Trim();
                    if (double.TryParse(entered, NumberStyles.Float, CultureInfo.InvariantCulture, out var temperature) &&
                        temperature is >= 0 and <= 2)
                    {
                        SetConfigNumber("temperature", temperature);
                        Console.WriteLine($"Temperature saved: {temperature}");
                    }
                    else if (!string.IsNullOrEmpty(entered))
                    {
                        Console.WriteLine("Invalid temperature; nothing changed.");
                    }
                    Pause();
                    break;
                }
                case "27":
                {
                    var current = ReadConfigValue("maxSteps") ?? "0";
                    Console.Write($"Max steps 0-10000 (0 = unlimited) [{current}]: ");
                    var entered = Console.ReadLine()?.Trim();
                    if (int.TryParse(entered, out var steps) && steps is >= 0 and <= 10000)
                    {
                        SetConfigInt("maxSteps", steps);
                        Console.WriteLine($"Max steps saved: {(steps == 0 ? "unlimited" : steps.ToString())}");
                    }
                    else if (!string.IsNullOrEmpty(entered))
                    {
                        Console.WriteLine("Invalid number; nothing changed.");
                    }
                    Pause();
                    break;
                }
                case "28":
                {
                    var current = ReadConfigValue("maxReviewRounds") ?? "4";
                    Console.Write($"Review rounds 0-50 [{current}]: ");
                    var entered = Console.ReadLine()?.Trim();
                    if (int.TryParse(entered, out var rounds) && rounds is >= 0 and <= 50)
                    {
                        SetConfigInt("maxReviewRounds", rounds);
                        Console.WriteLine($"Review rounds saved: {rounds}");
                    }
                    else if (!string.IsNullOrEmpty(entered))
                    {
                        Console.WriteLine("Invalid number; nothing changed.");
                    }
                    Pause();
                    break;
                }
                case "29":
                {
                    var enabled = ReadConfigBool("autoApprove", false);
                    SetConfigBool("autoApprove", !enabled);
                    Console.WriteLine($"Auto-approve {(!enabled ? "enabled" : "disabled")}.");
                    Pause();
                    break;
                }
                case "30":
                {
                    var chats = ChatManager.List();                    if (chats.Count == 0)
                    {
                        Console.WriteLine("No saved chats yet.");
                        Pause();
                        break;
                    }
                    for (var index = 0; index < chats.Count; index++)
                        Console.WriteLine($"{index + 1,2}. {chats[index].Title}  ({chats[index].MessageCount} messages)");
                    Console.Write("chat number (blank cancels): ");
                    if (!int.TryParse(Console.ReadLine(), out var number) || number < 1 || number > chats.Count)
                        break;
                    var chat = chats[number - 1];
                    Console.Write("r) rename  d) delete  (blank cancels): ");
                    var action = Console.ReadLine()?.Trim().ToLowerInvariant();
                    if (action == "r")
                    {
                        Console.Write($"New title [{chat.Title}]: ");
                        var title = Console.ReadLine()?.Trim();
                        if (!string.IsNullOrEmpty(title) && ChatManager.Rename(chat.Id, title))
                            Console.WriteLine("Renamed.");
                    }
                    else if (action == "d" && Confirm($"Delete \"{chat.Title}\"?"))
                    {
                        ChatManager.Delete(chat.Id);
                        Console.WriteLine("Deleted.");
                    }
                    Pause();
                    break;
                }
                case "31":
                {
                    var enabled = ReadConfigBool("liquidGlass", true);
                    SetConfigBool("liquidGlass", !enabled);
                    Console.WriteLine($"Liquid glass {(!enabled ? "enabled" : "disabled")}.");
                    Pause();
                    break;
                }
                case "32":
                {
                    var current = ReadConfigValue("userName") ?? "there";
                    Console.Write($"What should ScriptGPT call you? [{current}]: ");
                    var entered = Console.ReadLine()?.Trim();
                    if (!string.IsNullOrEmpty(entered))
                    {
                        SetConfigValue("userName", entered);
                        Console.WriteLine($"Name saved: {entered}");
                    }
                    Pause();
                    break;
                }
                case "33":
                {
                    var scriptgpt = FindOnPath("scriptgpt");
                    if (scriptgpt is null)
                    {
                        Console.WriteLine("ScriptGPT was not found.");
                    }
                    else
                    {
                        var result = Exec.Capture(scriptgpt, new[] { "ssh-status" }, timeoutMs: 30_000);
                        Console.WriteLine(result.Stdout.Trim());
                        if (result.Stderr.Trim().Length > 0)
                            Console.WriteLine(result.Stderr.Trim());
                    }
                    Pause();
                    break;
                }
                case "34":
                {
                    var scriptgpt = FindOnPath("scriptgpt");
                    if (scriptgpt is null)
                        Console.WriteLine("ScriptGPT was not found.");
                    else
                        Exec.Interactive(scriptgpt, new[] { "ssh-setup" });
                    Pause();
                    break;
                }
                case "35":
                {
                    var scriptgpt = FindOnPath("scriptgpt");
                    if (scriptgpt is null)
                    {
                        Console.WriteLine("ScriptGPT was not found.");
                        Pause();
                        break;
                    }
                    var list = Exec.Capture(scriptgpt, new[] { "plugins" }, timeoutMs: 30_000);
                    Console.WriteLine(list.Stdout.Trim());
                    if (list.Stderr.Trim().Length > 0)
                        Console.WriteLine(list.Stderr.Trim());
                    Console.Write("plugin name to toggle (blank cancels): ");
                    var name = Console.ReadLine()?.Trim();
                    if (!string.IsNullOrEmpty(name))
                    {
                        var isEnabled = ReadConfigList("enabledPlugins")
                            .Contains(name, StringComparer.OrdinalIgnoreCase);
                        var toggle = Exec.Capture(
                            scriptgpt,
                            new[] { "plugins", isEnabled ? "disable" : "enable", name },
                            timeoutMs: 30_000);
                        Console.WriteLine((toggle.Stdout + toggle.Stderr).Trim());
                    }
                    Pause();
                    break;
                }
                case "38":
                {
                    var current = ReadConfigValue("thinkingLevel") ?? "normal";
                    Console.Write($"Thinking level (quick/normal/high/max) [{current}]: ");
                    var entered = Console.ReadLine()?.Trim().ToLowerInvariant();
                    if (entered is "quick" or "normal" or "high" or "max")
                    {
                        SetConfigValue("thinkingLevel", entered);
                        Console.WriteLine($"Thinking level saved: {entered}");
                    }
                    else if (!string.IsNullOrEmpty(entered))
                    {
                        Console.WriteLine("Invalid level; nothing changed.");
                    }
                    Pause();
                    break;
                }
                case "36":
                {
                    var enabled = ReadConfigBool("soundEffects", true);
                    SetConfigBool("soundEffects", !enabled);
                    Console.WriteLine($"Sound effects {(!enabled ? "enabled" : "disabled")}.");
                    Pause();
                    break;
                }
                case "37":
                {
                    var current = double.TryParse(
                        ReadConfigValue("typingVolume"),
                        NumberStyles.Float,
                        CultureInfo.InvariantCulture,
                        out var value) ? value : 0.7;
                    Console.Write($"Typing volume 0-100 [{Math.Round(current * 100)}]: ");
                    var entered = Console.ReadLine()?.Trim();
                    if (int.TryParse(entered, out var percent) && percent is >= 0 and <= 100)
                    {
                        SetConfigNumber("typingVolume", percent / 100.0);
                        Console.WriteLine($"Typing volume saved: {percent}%");
                    }
                    Pause();
                    break;
                }
                default:
                    Console.WriteLine("Unknown choice.");
                    Pause();
                    break;
            }
        }
    }

    private static void DrawHeader(
        Permissions permissions,
        string model,
        string ollamaUrl,
        bool ollamaUp,
        bool dirty)
    {
        var saved = File.Exists(PermissionsStore.PermissionsPath) ? "" : "  (defaults, not saved yet)";
        ConsoleUi.Box("ScriptGPT Companion", new[]
        {
            "Manage what the ScriptGPT AI is allowed to do.",
            "",
            $"permissions  {PrettyPath(PermissionsStore.PermissionsPath)}{saved}",
            $"model        {model}",
            $"ollama       {ConsoleUi.Glyph("●", "*")} {(ollamaUp ? "running" : "offline")}  {ollamaUrl}",
            $"profile      {permissions.Profile}{(dirty ? "   [unsaved changes]" : "")}",
        });
    }

    private static void DrawMenu(Permissions permissions, string? selectedKey, bool showHint)
    {
        void Row(string key, string label, string value, ConsoleColor? color = null) =>
            ConsoleUi.Row(key, label, value, color, selected: key == selectedKey);

        ConsoleUi.Section("Capabilities");
        Row("1", "Read-only mode", ConsoleUi.OnOff(permissions.ReadOnly), ConsoleUi.OnOffColor(permissions.ReadOnly));
        Row("2", "Allow dangerous tools", ConsoleUi.OnOff(permissions.AllowDangerousTools), ConsoleUi.OnOffColor(permissions.AllowDangerousTools));
        Row("3", "Auto-approve dangerous", ConsoleUi.OnOff(permissions.AutoApproveDangerous), ConsoleUi.OnOffColor(permissions.AutoApproveDangerous));
        Row("4", "No Admin mode", ConsoleUi.OnOff(!permissions.AllowAdmin), ConsoleUi.OnOffColor(!permissions.AllowAdmin));
        Row("5", "Offline mode", ConsoleUi.OnOff(permissions.OfflineMode), ConsoleUi.OnOffColor(permissions.OfflineMode));
        Row("6", "Network access", ConsoleUi.OnOff(permissions.Network), ConsoleUi.OnOffColor(permissions.Network));
        Row("7", "SSH tools", ConsoleUi.OnOff(permissions.Ssh), ConsoleUi.OnOffColor(permissions.Ssh));
        Row("8", "Browser tools", ConsoleUi.OnOff(permissions.Browser), ConsoleUi.OnOffColor(permissions.Browser));
        Row("9", "Hardware tools", ConsoleUi.OnOff(permissions.Hardware), ConsoleUi.OnOffColor(permissions.Hardware));

        ConsoleUi.Section("Tool access");
        Row("10", "Allowed tools", ShortList(permissions.AllowedTools, "all"));
        Row("11", "Denied tools", ShortList(permissions.DeniedTools));
        Row("12", "Confirm tools", ShortList(permissions.ConfirmTools));

        ConsoleUi.Section("Paths & hosts");
        Row("13", "Allowed paths", ShortList(permissions.AllowedPaths, "any"));
        Row("14", "Denied paths", ShortList(permissions.DeniedPaths));
        Row("15", "Allowed SSH hosts", ShortList(permissions.AllowedSshHosts, "any"));
        Row("16", "Blocked command rules", permissions.DeniedCommandPatterns.Count.ToString());

        ConsoleUi.Section("Actions");
        Row("17", "Apply profile", $"current: {permissions.Profile}");
        Row("18", "View audit log", $"{AuditReader.Count()} entries");
        Row("19", "Launch ScriptGPT", "");
        Row("20", "Show effective JSON", "");

        ConsoleUi.Section("Voice");
        Row("21", "Wake word", ReadConfigValue("wakeWord") ?? "ScriptGPT");
        var voiceEnabled = ReadConfigBool("voiceEnabled", true);
        Row("22", "Voice chat", ConsoleUi.OnOff(voiceEnabled), ConsoleUi.OnOffColor(voiceEnabled));
        var voiceName = ReadConfigValue("voiceName") ?? "";
        Row("23", "Voice", voiceName.Length > 0 ? voiceName : "default");

        ConsoleUi.Section("AI settings");
        Row("24", "Model", ReadConfigValue("model") ?? "unknown");
        Row("25", "Ollama URL", ReadConfigValue("ollamaUrl") ?? "http://localhost:11434");
        Row("26", "Temperature", ReadConfigValue("temperature") ?? "0.2");
        var maxStepsText = ReadConfigValue("maxSteps") ?? "0";
        Row("27", "Max steps", maxStepsText == "0" ? "unlimited" : maxStepsText);
        Row("28", "Review rounds", ReadConfigValue("maxReviewRounds") ?? "4");
        var autoApprove = ReadConfigBool("autoApprove", false);
        Row("29", "Auto-approve", ConsoleUi.OnOff(autoApprove), ConsoleUi.OnOffColor(autoApprove));
        Row("38", "Thinking level", ReadConfigValue("thinkingLevel") ?? "normal");

        ConsoleUi.Section("Chats");
        Row("30", "Manage chats", $"{ChatManager.List().Count} saved");

        ConsoleUi.Section("Appearance");
        var liquidGlass = ReadConfigBool("liquidGlass", true);
        Row("31", "Liquid glass", ConsoleUi.OnOff(liquidGlass), ConsoleUi.OnOffColor(liquidGlass));
        var soundEffects = ReadConfigBool("soundEffects", true);
        Row("36", "Sound effects", ConsoleUi.OnOff(soundEffects), ConsoleUi.OnOffColor(soundEffects));
        var typingVolume = double.TryParse(
            ReadConfigValue("typingVolume"),
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out var volumeValue) ? volumeValue : 0.7;
        Row("37", "Typing volume", $"{Math.Round(typingVolume * 100)}%");

        ConsoleUi.Section("Personalization");
        Row("32", "Your name", ReadConfigValue("userName") ?? "there");

        ConsoleUi.Section("System");
        Row("33", "SSH status", "");
        Row("34", "SSH setup", "");

        ConsoleUi.Section("Plugins");
        Row("35", "Manage plugins", $"{ReadConfigList("enabledPlugins").Count} enabled");

        ConsoleUi.Section("Exit");
        Row("0", "Save & exit", "");
        Row("x", "Exit without saving", "");

        if (showHint)
            ConsoleUi.Line("  ↑/↓ or a/d to move  ·  Enter to select  ·  s saves & exits  ·  q quits", ConsoleColor.DarkGray);
        Console.WriteLine();
    }

    private static void ApplyProfile(ref Permissions permissions, ref bool dirty)
    {
        Console.WriteLine("Profiles: " + string.Join(", ", PermissionsStore.PresetNames()));
        Console.Write("profile> ");
        var name = Console.ReadLine()?.Trim();
        if (string.IsNullOrEmpty(name))
            return;
        if (!PermissionsStore.PresetNames().Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            Console.WriteLine($"Unknown profile '{name}'.");
            Pause();
            return;
        }
        permissions = PermissionsStore.Preset(name);
        dirty = true;
    }

    private static void Launch(Permissions permissions, ref bool dirty)
    {
        if (dirty && Confirm("Save changes before launching?"))
        {
            PermissionsStore.Save(permissions);
            dirty = false;
        }

        var executable = FindOnPath("scriptgpt");
        if (executable is null)
        {
            Console.WriteLine("scriptgpt was not found on PATH. Install it from the ScriptGPT repository first.");
            Pause();
            return;
        }

        Console.WriteLine($"Starting {executable} ...");
        var psi = new ProcessStartInfo(executable) { UseShellExecute = false };
        using var process = Process.Start(psi);
        process?.WaitForExit();
        Pause();
    }

    private static void ShowAudit(int count)
    {
        var entries = AuditReader.Tail(count);
        if (entries.Count == 0)
        {
            Console.WriteLine("No audit entries yet. Run ScriptGPT first.");
            return;
        }
        Console.WriteLine($"Last {entries.Count} audit entries from {PermissionsStore.AuditPath}:");
        foreach (var entry in entries)
        {
            ConsoleUi.Line($"{entry.Timestamp}  {entry.Decision,-12} {entry.Tool}", ConsoleColor.Gray);
            var result = entry.Result.Replace("\r", " ").Replace("\n", " ");
            if (result.Length > 140)
                result = result[..140] + "...";
            Console.WriteLine("    " + result);
        }
    }

    private static List<string> EditList(string label, List<string> current)
    {
        Console.WriteLine($"{label} - comma separated, blank clears, '!' cancels");
        Console.WriteLine("current: " + (current.Count == 0 ? "(empty)" : string.Join(", ", current)));
        Console.Write("new> ");
        var line = Console.ReadLine();
        if (line is null || line.Trim() == "!")
            return current;
        return PermissionEditing.ParseList(line);
    }

    private static string ShortList(List<string> items, string empty = "(none)")
    {
        if (items.Count == 0)
            return empty;
        var text = string.Join(", ", items);
        return text.Length <= 46 ? text : text[..46] + "...";
    }

    private static string PrettyPath(string path)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return path.StartsWith(home, StringComparison.Ordinal) ? "~" + path[home.Length..] : path;
    }

    private static string? ReadConfigValue(string property)
    {
        try
        {
            if (!File.Exists(PermissionsStore.ConfigPath))
                return null;
            using var document = JsonDocument.Parse(File.ReadAllText(PermissionsStore.ConfigPath));
            foreach (var item in document.RootElement.EnumerateObject())
            {
                if (!item.Name.Equals(property, StringComparison.OrdinalIgnoreCase))
                    continue;
                return item.Value.ValueKind switch
                {
                    JsonValueKind.String => item.Value.GetString(),
                    JsonValueKind.Number => item.Value.GetRawText(),
                    JsonValueKind.True => "true",
                    JsonValueKind.False => "false",
                    _ => null,
                };
            }
        }
        catch (JsonException)
        {
            // ignore a broken config
        }
        return null;
    }

    private static void SetConfigValue(string key, string value) =>
        SetConfigNode(key, JsonValue.Create(value));

    private static void SetConfigBool(string key, bool value) =>
        SetConfigNode(key, JsonValue.Create(value));

    private static void SetConfigNumber(string key, double value) =>
        SetConfigNode(key, JsonValue.Create(value));

    private static void SetConfigInt(string key, int value) =>
        SetConfigNode(key, JsonValue.Create(value));

    private static void SetConfigNode(string key, JsonNode? value)
    {
        Directory.CreateDirectory(PermissionsStore.ConfigDir);
        JsonObject root;
        if (File.Exists(PermissionsStore.ConfigPath))
        {
            try
            {
                root = JsonNode.Parse(File.ReadAllText(PermissionsStore.ConfigPath)) as JsonObject
                       ?? new JsonObject();
            }
            catch (JsonException)
            {
                root = new JsonObject();
            }
        }
        else
        {
            root = new JsonObject();
        }
        root[key] = value;
        File.WriteAllText(
            PermissionsStore.ConfigPath,
            root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
    }

    private static List<string> ReadConfigList(string property)
    {
        try
        {
            if (!File.Exists(PermissionsStore.ConfigPath))
                return new List<string>();
            using var document = JsonDocument.Parse(File.ReadAllText(PermissionsStore.ConfigPath));
            foreach (var item in document.RootElement.EnumerateObject())
            {
                if (!item.Name.Equals(property, StringComparison.OrdinalIgnoreCase) ||
                    item.Value.ValueKind != JsonValueKind.Array)
                    continue;
                return item.Value.EnumerateArray()
                    .Where(value => value.ValueKind == JsonValueKind.String)
                    .Select(value => value.GetString() ?? "")
                    .Where(value => value.Length > 0)
                    .ToList();
            }
        }
        catch (JsonException)
        {
            // ignore a broken config
        }
        return new List<string>();
    }

    private static bool ReadConfigBool(string property, bool fallback)
    {
        try
        {
            if (!File.Exists(PermissionsStore.ConfigPath))
                return fallback;
            using var document = JsonDocument.Parse(File.ReadAllText(PermissionsStore.ConfigPath));
            foreach (var item in document.RootElement.EnumerateObject())
            {
                if (item.Name.Equals(property, StringComparison.OrdinalIgnoreCase) &&
                    (item.Value.ValueKind == JsonValueKind.True || item.Value.ValueKind == JsonValueKind.False))
                    return item.Value.GetBoolean();
            }
        }
        catch (JsonException)
        {
            // ignore a broken config
        }
        return fallback;
    }

    private static bool CheckOllama(string url)
    {
        try
        {
            using var response = Http.GetAsync(url.TrimEnd('/') + "/api/tags").GetAwaiter().GetResult();
            return response.IsSuccessStatusCode;
        }
        catch
        {
            return false;
        }
    }

    private static string? FindOnPath(string name)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(directory, name);
            if (File.Exists(candidate))
                return candidate;
            if (OperatingSystem.IsWindows() && File.Exists(candidate + ".exe"))
                return candidate + ".exe";
        }

        if (name == "scriptgpt")
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var fallback = OperatingSystem.IsWindows()
                ? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "ScriptGPT", "bin", "scriptgpt.cmd")
                : Path.Combine(home, ".local", "bin", "scriptgpt");
            if (File.Exists(fallback))
                return fallback;
        }
        return null;
    }

    private static bool Confirm(string question)
    {
        ConsoleUi.Write($"{ConsoleUi.Glyph("?", "?")} {question} ", ConsoleColor.Yellow);
        ConsoleUi.Write("[y/N] ", ConsoleColor.DarkGray);
        return Console.ReadLine()?.Trim().ToLowerInvariant() is "y" or "yes";
    }

    private static void Pause()
    {
        ConsoleUi.Write("press enter to continue...", ConsoleColor.DarkGray);
        Console.ReadLine();
    }

    private static string Value(string[] args, ref int index, string option)
    {
        if (index + 1 >= args.Length)
            throw new ArgumentException($"{option} needs a value");
        return args[++index];
    }

    private static void PrintHelp()
    {
        Console.WriteLine("""
ScriptGPT Companion - manage ScriptGPT's permissions and capabilities.

Usage:
  scriptgpt-companion                     interactive app (GUI when available)
  scriptgpt-companion --gui               force the graphical app
  scriptgpt-companion --cli               force the terminal menu
  scriptgpt-companion --update            install the latest companion release
  scriptgpt-companion --version           print the companion version
  scriptgpt-companion --show              print the effective permissions JSON
  scriptgpt-companion --path              print the permissions file path
  scriptgpt-companion --profile <name>     apply a profile and save (readonly, safe, standard, full)
  scriptgpt-companion --set key=value      change one setting and save (repeatable)
  scriptgpt-companion --reset             reset to the standard profile and save
  scriptgpt-companion --audit [count]      show recent ScriptGPT tool calls
  scriptgpt-companion --help              show this help

Examples:
  scriptgpt-companion --profile safe
  scriptgpt-companion --set network=false --set allowedSshHosts=myserver,*.example.com
  scriptgpt-companion --set deniedPaths="~/.ssh,~/secrets"
  scriptgpt-companion --audit 50
""");
    }

    private sealed class Options
    {
        public bool Show { get; set; }
        public bool ShowPath { get; set; }
        public bool Reset { get; set; }
        public string? Profile { get; set; }
        public List<string> SetValues { get; } = new();
        public int? Audit { get; set; }
        public bool ForceGui { get; set; }
        public bool ForceCli { get; set; }
        public bool Update { get; set; }
        public bool ShowVersion { get; set; }
    }
}
