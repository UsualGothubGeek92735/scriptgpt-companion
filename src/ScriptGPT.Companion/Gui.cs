using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace ScriptGPT.Companion;

public static partial class Program
{
    private const string Gtk = "libgtk-3.so.0";
    private const string Gdk = "libgdk-3.so.0";
    private const string GObject = "libgobject-2.0.so.0";
    private const string Glib = "libglib-2.0.so.0";

    private delegate void WidgetCallback(IntPtr widget, IntPtr data);
    private delegate int IdleCallback(IntPtr data);

    private sealed record GuiToggle(string Label, Func<bool> Get, Action<bool> Set);

    private static readonly List<GuiToggle> GuiToggles = new();
    private static readonly List<IntPtr> GuiSwitches = new();
    private static Permissions _guiPermissions = new();
    private static IntPtr _guiWindow;
    private static IntPtr _guiStatus;
    private static IntPtr _guiProfileCombo;
    private static IntPtr _guiTypingCombo;
    private static IntPtr _guiVolumeScale;
    private static IntPtr _guiThinkingCombo;
    private static bool _guiRefreshing;

    private static readonly string[] TypingStyles = { "clicky", "clacky", "thocky", "creamy", "poppy" };

    private static readonly WidgetCallback OnGuiDestroy = (_, _) => gtk_main_quit();
    private static readonly WidgetCallback OnGuiSwitch = (widget, data) =>
    {
        if (_guiRefreshing)
            return;
        var index = data.ToInt32();
        if (index < 0 || index >= GuiToggles.Count)
            return;
        var value = gtk_switch_get_active(widget) != 0;
        GuiToggles[index].Set(value);
        SetGuiStatus($"Saved: {GuiToggles[index].Label} = {(value ? "on" : "off")}");
    };
    private static readonly WidgetCallback OnGuiProfileChanged = (_, _) => ApplyGuiProfile();
    private static readonly WidgetCallback OnGuiThinkingChanged = (_, _) =>
    {
        if (_guiRefreshing)
            return;
        var text = gtk_combo_box_text_get_active_text(_guiThinkingCombo);
        var level = Marshal.PtrToStringUTF8(text) ?? "";
        g_free(text);
        if (level.Length == 0)
            return;
        SetConfigValue("thinkingLevel", level);
        SetGuiStatus($"Thinking level: {level}");
    };    private static readonly WidgetCallback OnGuiTypingChanged = (_, _) => ApplyGuiTypingSound();
    private static readonly WidgetCallback OnGuiVolumeChanged = (_, _) =>
    {
        if (_guiRefreshing)
            return;
        var value = gtk_range_get_value(_guiVolumeScale);
        SetConfigNumber("typingVolume", Math.Round(value / 100.0, 2));
        SetGuiStatus($"Typing volume: {value:0}%");
    };
    private static readonly WidgetCallback OnGuiPreview = (_, _) => PreviewTypingSound();
    private static readonly WidgetCallback OnGuiSshStatus = (_, _) => ShowGuiInfo("SSH status", RunScriptGpt("ssh-status"));
    private static readonly WidgetCallback OnGuiSshSetup = (_, _) =>
        RunInTerminal($"{FindOnPath("scriptgpt") ?? "scriptgpt"} ssh-setup");
    private static readonly WidgetCallback OnGuiPlugins = (_, _) => ManageGuiPlugins();
    private static readonly WidgetCallback OnGuiChats = (_, _) => ManageGuiChats();
    private static readonly WidgetCallback OnGuiUpdate = (_, _) => UpdateCompanionFromGui();
    private static readonly WidgetCallback OnGuiLaunch = (_, _) => LaunchScriptGptFromGui();
    private static readonly WidgetCallback OnGuiQuit = (_, _) => gtk_widget_destroy(_guiWindow);
    private static readonly IdleCallback OnGuiIdle = InvokeGuiIdle;

    public static bool TryRunGui()
    {
        if (!OperatingSystem.IsLinux())
            return false;
        try
        {
            if (gtk_init_check(IntPtr.Zero, IntPtr.Zero) == 0)
                return false;
            _guiPermissions = PermissionsStore.Load();
            BuildGuiToggles();
            BuildGuiWindow();
            gtk_widget_show_all(_guiWindow);
            gtk_window_maximize(_guiWindow);
            if (ReadConfigBool("autoUpdate", true))
            {
                _ = Task.Run(() =>
                {
                    var result = Updater.CheckAndInstall(
                        progress: message => GuiPost(() => SetGuiStatus(message)));
                    if (result.Installed || result.UpdateAvailable)
                        GuiPost(() => SetGuiStatus(result.Message));
                });
            }
            gtk_main();
            return true;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    private static void BuildGuiToggles()
    {
        GuiToggles.Clear();
        void Permission(string label, Func<bool> get, Action<bool> set) =>
            GuiToggles.Add(new GuiToggle(label, get, value =>
            {
                set(value);
                PermissionsStore.Save(_guiPermissions);
            }));

        Permission("Read-only mode", () => _guiPermissions.ReadOnly, value => _guiPermissions.ReadOnly = value);
        Permission("Allow dangerous tools", () => _guiPermissions.AllowDangerousTools, value => _guiPermissions.AllowDangerousTools = value);
        Permission("Auto-approve dangerous", () => _guiPermissions.AutoApproveDangerous, value => _guiPermissions.AutoApproveDangerous = value);
        Permission("No Admin mode", () => !_guiPermissions.AllowAdmin, value => _guiPermissions.AllowAdmin = !value);
        Permission("Offline mode", () => _guiPermissions.OfflineMode, value => _guiPermissions.OfflineMode = value);
        Permission("Network access", () => _guiPermissions.Network, value => _guiPermissions.Network = value);
        Permission("SSH tools", () => _guiPermissions.Ssh, value => _guiPermissions.Ssh = value);
        Permission("Browser tools", () => _guiPermissions.Browser, value => _guiPermissions.Browser = value);
        Permission("Hardware tools", () => _guiPermissions.Hardware, value => _guiPermissions.Hardware = value);

        GuiToggles.Add(new GuiToggle("Voice chat", () => ReadConfigBool("voiceEnabled", true), value => SetConfigBool("voiceEnabled", value)));
        GuiToggles.Add(new GuiToggle("Liquid glass", () => ReadConfigBool("liquidGlass", true), value => SetConfigBool("liquidGlass", value)));
        GuiToggles.Add(new GuiToggle("Sound effects", () => ReadConfigBool("soundEffects", true), value => SetConfigBool("soundEffects", value)));
        GuiToggles.Add(new GuiToggle("Auto-update", () => ReadConfigBool("autoUpdate", true), value => SetConfigBool("autoUpdate", value)));
        GuiToggles.Add(new GuiToggle("Auto-approve", () => ReadConfigBool("autoApprove", false), value => SetConfigBool("autoApprove", value)));
    }

    private static void BuildGuiWindow()
    {
        ApplyGuiCss();
        _guiWindow = gtk_window_new(0);
        gtk_window_set_title(_guiWindow, "ScriptGPT Companion");
        var screen = gdk_screen_get_default();
        gtk_window_set_default_size(_guiWindow, gdk_screen_get_width(screen), gdk_screen_get_height(screen));
        gtk_window_set_icon_name(_guiWindow, "scriptgpt-companion");
        gtk_window_set_position(_guiWindow, 1);
        g_signal_connect_data(_guiWindow, "destroy", FpGui(OnGuiDestroy), IntPtr.Zero, IntPtr.Zero, 0);

        var root = gtk_box_new(1, 0);
        gtk_container_add(_guiWindow, root);

        var header = gtk_box_new(1, 10);
        AddGuiClass(header, "header");
        gtk_box_pack_start(root, header, false, false, 0);
        gtk_box_pack_start(header, GuiLabel("<span size=\"large\" weight=\"bold\">◆ ScriptGPT Companion</span>", "brand"), false, false, 0);
        gtk_box_pack_start(header, GuiLabel($"Permissions, settings and system · v{Updater.CurrentVersion().ToString(3)}", "sub"), false, false, 0);
        _guiStatus = GuiLabel("Ready", "status");
        gtk_box_pack_end(header, _guiStatus, false, false, 0);

        var scrolled = gtk_scrolled_window_new(IntPtr.Zero, IntPtr.Zero);
        gtk_scrolled_window_set_policy(scrolled, 1, 1);
        var content = gtk_box_new(1, 5);
        AddGuiClass(content, "content");
        gtk_container_add(scrolled, content);
        gtk_box_pack_start(root, scrolled, true, true, 0);

        AddGuiSection(content, "Permissions");
        for (var index = 0; index < 9; index++)
            gtk_box_pack_start(content, GuiSwitchRow(index), false, false, 0);

        AddGuiSection(content, "App settings");
        for (var index = 9; index < GuiToggles.Count; index++)
            gtk_box_pack_start(content, GuiSwitchRow(index), false, false, 0);

        AddGuiSection(content, "Style");
        _guiProfileCombo = gtk_combo_box_text_new();
        foreach (var name in PermissionsStore.PresetNames())
            gtk_combo_box_text_append_text(_guiProfileCombo, name);
        var presets = PermissionsStore.PresetNames().ToList();
        var profileIndex = presets.IndexOf(_guiPermissions.Profile);
        gtk_combo_box_set_active(_guiProfileCombo, profileIndex >= 0 ? profileIndex : 0);
        g_signal_connect_data(_guiProfileCombo, "changed", FpGui(OnGuiProfileChanged), IntPtr.Zero, IntPtr.Zero, 0);
        gtk_box_pack_start(content, GuiComboRow("Permission profile", _guiProfileCombo), false, false, 0);

        _guiThinkingCombo = gtk_combo_box_text_new();
        var levels = new[] { "quick", "normal", "high", "max" };
        foreach (var level in levels)
            gtk_combo_box_text_append_text(_guiThinkingCombo, level);
        var thinking = ReadConfigValue("thinkingLevel") ?? "normal";
        var thinkingIndex = Array.FindIndex(
            levels,
            level => level.Equals(thinking, StringComparison.OrdinalIgnoreCase));
        gtk_combo_box_set_active(_guiThinkingCombo, thinkingIndex >= 0 ? thinkingIndex : 1);
        g_signal_connect_data(_guiThinkingCombo, "changed", FpGui(OnGuiThinkingChanged), IntPtr.Zero, IntPtr.Zero, 0);
        gtk_box_pack_start(content, GuiComboRow("Thinking level", _guiThinkingCombo), false, false, 0);

        _guiTypingCombo = gtk_combo_box_text_new();
        foreach (var style in TypingStyles)
            gtk_combo_box_text_append_text(_guiTypingCombo, style);
        var currentStyle = ReadConfigValue("typingSound") ?? "clicky";
        var styleIndex = Array.FindIndex(TypingStyles, style => style.Equals(currentStyle, StringComparison.OrdinalIgnoreCase));
        gtk_combo_box_set_active(_guiTypingCombo, styleIndex >= 0 ? styleIndex : 0);
        g_signal_connect_data(_guiTypingCombo, "changed", FpGui(OnGuiTypingChanged), IntPtr.Zero, IntPtr.Zero, 0);
        var typingRow = GuiComboRow("Typing sound", _guiTypingCombo);
        var preview = Button("Preview", OnGuiPreview);
        gtk_box_pack_start(typingRow, preview, false, false, 0);
        gtk_box_pack_start(content, typingRow, false, false, 0);

        var volume = double.TryParse(
            ReadConfigValue("typingVolume"),
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out var volumeValue) ? volumeValue : 0.7;
        _guiVolumeScale = gtk_scale_new_with_range(0, 0, 100, 5);
        gtk_range_set_value(_guiVolumeScale, Math.Clamp(volume, 0, 1) * 100);
        g_signal_connect_data(_guiVolumeScale, "value-changed", FpGui(OnGuiVolumeChanged), IntPtr.Zero, IntPtr.Zero, 0);
        var volumeRow = gtk_box_new(0, 10);
        gtk_box_pack_start(volumeRow, GuiLabel("Typing volume", "row-label"), false, false, 0);
        gtk_box_pack_start(volumeRow, _guiVolumeScale, true, true, 0);
        gtk_box_pack_start(content, volumeRow, false, false, 0);

        AddGuiSection(content, "Tools");
        var tools = gtk_box_new(1, 5);
        gtk_box_pack_start(content, tools, false, false, 0);
        AddGuiButtonRow(tools, Button("SSH status", OnGuiSshStatus), Button("SSH setup", OnGuiSshSetup));
        AddGuiButtonRow(tools, Button("Plugins", OnGuiPlugins), Button("Chats", OnGuiChats));
        AddGuiButtonRow(tools, Button("Update companion", OnGuiUpdate), Button("Launch ScriptGPT", OnGuiLaunch));

        var footer = gtk_box_new(0, 8);
        AddGuiClass(footer, "footer");
        gtk_box_pack_end(root, footer, false, false, 0);
        gtk_box_pack_start(footer, Button("Quit", OnGuiQuit), true, true, 0);
    }

    private static void AddGuiSection(IntPtr parent, string title)
    {
        var label = GuiLabel(title.ToUpperInvariant(), "section");
        gtk_box_pack_start(parent, label, false, false, 8);
    }

    private static void AddGuiButtonRow(IntPtr parent, params IntPtr[] buttons)
    {
        var row = gtk_box_new(0, 5);
        foreach (var button in buttons)
            gtk_box_pack_start(row, button, true, true, 0);
        gtk_box_pack_start(parent, row, false, false, 0);
    }

    private static IntPtr GuiSwitchRow(int index)
    {
        var toggle = GuiToggles[index];
        var row = gtk_box_new(0, 10);
        gtk_box_pack_start(row, GuiLabel(toggle.Label, "row-label"), true, true, 0);
        var widget = gtk_switch_new();
        gtk_switch_set_active(widget, toggle.Get() ? 1 : 0);
        g_signal_connect_data(widget, "notify::active", FpGui(OnGuiSwitch), new IntPtr(index), IntPtr.Zero, 0);
        gtk_box_pack_end(row, widget, false, false, 0);
        GuiSwitches.Add(widget);
        return row;
    }

    private static IntPtr GuiComboRow(string label, IntPtr combo)
    {
        var row = gtk_box_new(0, 10);
        gtk_box_pack_start(row, GuiLabel(label, "row-label"), true, true, 0);
        gtk_box_pack_start(row, combo, false, false, 0);
        return row;
    }

    private static void ApplyGuiProfile()
    {
        if (_guiRefreshing)
            return;
        var text = gtk_combo_box_text_get_active_text(_guiProfileCombo);
        var name = Marshal.PtrToStringUTF8(text) ?? "";
        g_free(text);
        if (name.Length == 0)
            return;
        var previous = _guiPermissions.Profile;
        if (!ShowGuiConfirm($"Apply the {name} profile?\n\nThis overwrites the current permission settings."))
        {
            var presets = PermissionsStore.PresetNames().ToList();
            _guiRefreshing = true;
            gtk_combo_box_set_active(_guiProfileCombo, Math.Max(0, presets.IndexOf(previous)));
            _guiRefreshing = false;
            return;
        }
        _guiPermissions = PermissionsStore.Preset(name);
        PermissionsStore.Save(_guiPermissions);
        RefreshGuiSwitches();
        SetGuiStatus($"Applied profile: {name}");
    }

    private static void ApplyGuiTypingSound()
    {
        if (_guiRefreshing)
            return;
        var text = gtk_combo_box_text_get_active_text(_guiTypingCombo);
        var name = Marshal.PtrToStringUTF8(text) ?? "";
        g_free(text);
        if (name.Length == 0)
            return;
        SetConfigValue("typingSound", name);
        SetGuiStatus($"Typing sound: {name}");
        PreviewTypingSound();
    }

    private static void PreviewTypingSound()
    {
        var scriptgpt = FindOnPath("scriptgpt");
        if (scriptgpt is null)
            return;
        var text = gtk_combo_box_text_get_active_text(_guiTypingCombo);
        var name = Marshal.PtrToStringUTF8(text) ?? "clicky";
        g_free(text);
        Exec.Capture(scriptgpt, new[] { "sound-preview", "typing", name }, timeoutMs: 10_000);
    }

    private static void RefreshGuiSwitches()
    {
        _guiRefreshing = true;
        for (var index = 0; index < GuiSwitches.Count && index < GuiToggles.Count; index++)
            gtk_switch_set_active(GuiSwitches[index], GuiToggles[index].Get() ? 1 : 0);
        _guiRefreshing = false;
    }

    private static void SetGuiStatus(string text) =>
        gtk_label_set_markup(_guiStatus, GuiEscape(text));

    private static string RunScriptGpt(params string[] args)
    {
        var scriptgpt = FindOnPath("scriptgpt");
        if (scriptgpt is null)
            return "ScriptGPT was not found.";
        var result = Exec.Capture(scriptgpt, args, timeoutMs: 60_000);
        return (result.Stdout + result.Stderr).Trim();
    }

    private static void RunInTerminal(string command)
    {
        var terminal = Exec.FindOnPath("x-terminal-emulator")
                       ?? Exec.FindOnPath("lxterminal")
                       ?? Exec.FindOnPath("xterm");
        if (terminal is null)
        {
            ShowGuiInfo("Terminal", $"Run this in a terminal:\n\n{command}");
            return;
        }
        try
        {
            var psi = new ProcessStartInfo(terminal) { UseShellExecute = false };
            psi.ArgumentList.Add("-e");
            psi.ArgumentList.Add("sh");
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(command + "; printf '\\nPress enter to close'; read _");
            Process.Start(psi);
        }
        catch (Exception ex)
        {
            ShowGuiInfo("Terminal", ex.Message);
        }
    }

    private static void ManageGuiPlugins()
    {
        var list = RunScriptGpt("plugins");
        ShowGuiInfo("Plugins", list);
        var name = ShowGuiInput("Plugins", "Plugin name to enable/disable:", "");
        if (string.IsNullOrWhiteSpace(name))
            return;
        var enabled = ReadConfigList("enabledPlugins").Contains(name, StringComparer.OrdinalIgnoreCase);
        var output = RunScriptGpt("plugins", enabled ? "disable" : "enable", name);
        SetGuiStatus(output.Length > 0 ? output : "Plugin updated.");
    }

    private static void ManageGuiChats()
    {
        var chats = ChatManager.List();
        if (chats.Count == 0)
        {
            ShowGuiInfo("Chats", "No saved chats yet.");
            return;
        }
        ShowGuiInfo(
            "Chats",
            string.Join(
                Environment.NewLine,
                chats.Select((chat, index) => $"{index + 1}. {chat.Title} ({chat.MessageCount} messages)")));
        var numberText = ShowGuiInput("Chats", "Chat number:", "");
        if (!int.TryParse(numberText, out var number) || number < 1 || number > chats.Count)
            return;
        var selected = chats[number - 1];
        var action = (ShowGuiInput("Chats", "r) rename   d) delete", "") ?? "").Trim().ToLowerInvariant();
        if (action == "r")
        {
            var title = ShowGuiInput("Rename chat", "New title:", selected.Title);
            if (!string.IsNullOrWhiteSpace(title) && ChatManager.Rename(selected.Id, title))
                SetGuiStatus("Chat renamed.");
        }
        else if (action == "d" && ShowGuiConfirm($"Delete \"{selected.Title}\"?"))
        {
            ChatManager.Delete(selected.Id);
            SetGuiStatus("Chat deleted.");
        }
    }

    private static void UpdateCompanionFromGui()
    {
        SetGuiStatus("Checking for companion updates...");
        _ = Task.Run(() =>
        {
            var result = Updater.CheckAndInstall(
                progress: message => GuiPost(() => SetGuiStatus(message)));
            GuiPost(() =>
            {
                SetGuiStatus(result.Message);
                ShowGuiInfo("Update companion", result.Message);
            });
        });
    }

    private static void LaunchScriptGptFromGui()
    {
        var scriptgpt = FindOnPath("scriptgpt");
        if (scriptgpt is null)
        {
            ShowGuiInfo("Launch ScriptGPT", "ScriptGPT was not found.");
            return;
        }
        try
        {
            var psi = new ProcessStartInfo(scriptgpt) { UseShellExecute = false };
            psi.ArgumentList.Add("--desktop");
            Process.Start(psi);
        }
        catch (Exception ex)
        {
            ShowGuiInfo("Launch ScriptGPT", ex.Message);
        }
    }

    private static void ShowGuiInfo(string title, string text)
    {
        var dialog = gtk_dialog_new();
        gtk_window_set_title(dialog, title);
        gtk_window_set_transient_for(dialog, _guiWindow);
        gtk_window_set_modal(dialog, 1);
        gtk_dialog_add_button(dialog, "Close", 0);
        var content = gtk_dialog_get_content_area(dialog);
        var label = GuiLabel(GuiEscape(text), "dialog-text");
        gtk_label_set_selectable(label, 1);
        var scrolled = gtk_scrolled_window_new(IntPtr.Zero, IntPtr.Zero);
        gtk_widget_set_size_request(scrolled, 620, 340);
        gtk_container_add(scrolled, label);
        gtk_box_pack_start(content, scrolled, true, true, 12);
        gtk_widget_show_all(dialog);
        gtk_dialog_run(dialog);
        gtk_widget_destroy(dialog);
    }

    private static bool ShowGuiConfirm(string question)
    {
        var dialog = gtk_dialog_new();
        gtk_window_set_title(dialog, "ScriptGPT Companion");
        gtk_window_set_transient_for(dialog, _guiWindow);
        gtk_window_set_modal(dialog, 1);
        gtk_dialog_add_button(dialog, "Cancel", 0);
        gtk_dialog_add_button(dialog, "OK", 1);
        var content = gtk_dialog_get_content_area(dialog);
        gtk_box_pack_start(content, GuiLabel(GuiEscape(question), "dialog-text"), false, false, 16);
        gtk_widget_show_all(dialog);
        var response = gtk_dialog_run(dialog);
        gtk_widget_destroy(dialog);
        return response == 1;
    }

    private static string? ShowGuiInput(string title, string prompt, string initial)
    {
        var dialog = gtk_dialog_new();
        gtk_window_set_title(dialog, title);
        gtk_window_set_transient_for(dialog, _guiWindow);
        gtk_window_set_modal(dialog, 1);
        gtk_dialog_add_button(dialog, "Cancel", 0);
        gtk_dialog_add_button(dialog, "Save", 1);
        gtk_dialog_set_default_response(dialog, 1);
        var content = gtk_dialog_get_content_area(dialog);
        gtk_box_pack_start(content, GuiLabel(GuiEscape(prompt), null), false, false, 12);
        var entry = gtk_entry_new();
        gtk_entry_set_text(entry, initial);
        gtk_entry_set_activates_default(entry, 1);
        gtk_box_pack_start(content, entry, false, false, 12);
        gtk_widget_show_all(dialog);
        var response = gtk_dialog_run(dialog);
        var value = Marshal.PtrToStringUTF8(gtk_entry_get_text(entry))?.Trim();
        gtk_widget_destroy(dialog);
        return response == 1 ? value : null;
    }

    private static IntPtr GuiLabel(string markup, string? cssClass)
    {
        var label = gtk_label_new(null);
        gtk_label_set_markup(label, markup);
        gtk_label_set_xalign(label, 0);
        gtk_label_set_line_wrap(label, 1);
        gtk_label_set_line_wrap_mode(label, 2);
        if (cssClass is not null)
            AddGuiClass(label, cssClass);
        return label;
    }

    private static IntPtr Button(string text, WidgetCallback callback)
    {
        var button = gtk_button_new_with_label(text);
        g_signal_connect_data(button, "clicked", FpGui(callback), IntPtr.Zero, IntPtr.Zero, 0);
        return button;
    }

    private static void AddGuiClass(IntPtr widget, string name) =>
        gtk_style_context_add_class(gtk_widget_get_style_context(widget), name);

    private static string GuiEscape(string value) =>
        value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    private static IntPtr FpGui(Delegate callback) => Marshal.GetFunctionPointerForDelegate(callback);

    private static void GuiPost(Action action)
    {
        var handle = GCHandle.Alloc(action);
        g_idle_add(FpGui(OnGuiIdle), GCHandle.ToIntPtr(handle));
    }

    private static int InvokeGuiIdle(IntPtr data)
    {
        var handle = GCHandle.FromIntPtr(data);
        try
        {
            if (handle.Target is Action action)
                action();
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
        }
        finally
        {
            handle.Free();
        }
        return 0;
    }

    private static void ApplyGuiCss()
    {
        const string css = """
window { background-color: #0f1217; color: #e2e9f1; }
label { color: #e2e9f1; }
.header {
  background-color: rgba(25, 30, 37, 0.85);
  background-image: linear-gradient(180deg, rgba(103,220,184,0.08), rgba(25,30,37,0));
  padding: 14px 20px;
  border-bottom: 1px solid rgba(255,255,255,0.08);
}
.brand { color: #67dcb8; }
.sub { color: #98a6b3; font-size: 10px; }
.status { color: #67dcb8; font-size: 10px; }
.section { color: #6d7b89; font-size: 9px; font-weight: 700; }
.row-label { color: #e2e9f1; font-size: 12px; }
.content { padding: 10px 20px 18px; }
.footer { padding: 10px 20px 16px; border-top: 1px solid rgba(255,255,255,0.08); }
switch {
  background-color: #29303a;
  border: 1px solid #43535b;
  border-radius: 999px;
  color: #e2e9f1;
}
switch:checked { background-color: #67dcb8; border-color: #67dcb8; color: #0d251f; }
switch slider { background-color: #e2e9f1; border-radius: 999px; }
switch:checked slider { background-color: #0d251f; }
button {
  background-image: none;
  background-color: rgba(41,48,58,0.9);
  color: #e2e9f1;
  border: 1px solid rgba(67,83,91,0.9);
  border-radius: 8px;
  padding: 5px 10px;
  box-shadow: none;
}
button:hover { background-color: rgba(39,67,61,0.9); border-color: rgba(103,220,184,0.45); }
entry {
  background-color: rgba(15,18,23,0.9);
  color: #e2e9f1;
  border: 1px solid rgba(64,75,89,0.9);
  border-radius: 8px;
  padding: 6px 9px;
}
entry:focus { border-color: #67dcb8; }
combobox, combobox button {
  background-image: none;
  background-color: rgba(41,48,58,0.9);
  color: #e2e9f1;
  border: 1px solid rgba(67,83,91,0.9);
  border-radius: 8px;
}
.dialog-text { font-family: monospace; font-size: 11px; }
""";

        var provider = gtk_css_provider_new();
        gtk_css_provider_load_from_data(provider, css, -1, IntPtr.Zero);
        gtk_style_context_add_provider_for_screen(gdk_screen_get_default(), provider, 800);
    }

    // ---------------------------------------------------------------- P/Invoke

    [DllImport(Gtk)] private static extern int gtk_init_check(IntPtr argc, IntPtr argv);
    [DllImport(Gtk)] private static extern void gtk_main();
    [DllImport(Gtk)] private static extern void gtk_main_quit();

    [DllImport(Gtk)] private static extern IntPtr gtk_window_new(int type);
    [DllImport(Gtk)] private static extern void gtk_window_set_title(IntPtr window, string title);
    [DllImport(Gtk)] private static extern void gtk_window_set_default_size(IntPtr window, int width, int height);
    [DllImport(Gtk)] private static extern void gtk_window_set_icon_name(IntPtr window, string name);
    [DllImport(Gtk)] private static extern void gtk_window_set_position(IntPtr window, int position);
    [DllImport(Gtk)] private static extern void gtk_window_maximize(IntPtr window);
    [DllImport(Gtk)] private static extern void gtk_window_set_modal(IntPtr window, int modal);
    [DllImport(Gtk)] private static extern void gtk_window_set_transient_for(IntPtr window, IntPtr parent);

    [DllImport(Gtk)] private static extern IntPtr gtk_box_new(int orientation, int spacing);
    [DllImport(Gtk)] private static extern void gtk_box_pack_start(IntPtr box, IntPtr child, bool expand, bool fill, uint padding);
    [DllImport(Gtk)] private static extern void gtk_box_pack_end(IntPtr box, IntPtr child, bool expand, bool fill, uint padding);
    [DllImport(Gtk)] private static extern void gtk_container_add(IntPtr container, IntPtr widget);

    [DllImport(Gtk)] private static extern IntPtr gtk_label_new(string? text);
    [DllImport(Gtk)] private static extern void gtk_label_set_markup(IntPtr label, string markup);
    [DllImport(Gtk)] private static extern void gtk_label_set_xalign(IntPtr label, float align);
    [DllImport(Gtk)] private static extern void gtk_label_set_line_wrap(IntPtr label, int wrap);
    [DllImport(Gtk)] private static extern void gtk_label_set_line_wrap_mode(IntPtr label, int mode);
    [DllImport(Gtk)] private static extern void gtk_label_set_selectable(IntPtr label, int selectable);

    [DllImport(Gtk)] private static extern IntPtr gtk_button_new_with_label(string label);
    [DllImport(Gtk)] private static extern IntPtr gtk_switch_new();
    [DllImport(Gtk)] private static extern void gtk_switch_set_active(IntPtr widget, int active);
    [DllImport(Gtk)] private static extern int gtk_switch_get_active(IntPtr widget);

    [DllImport(Gtk)] private static extern IntPtr gtk_combo_box_text_new();    [DllImport(Gtk)] private static extern void gtk_combo_box_text_append_text(IntPtr combo, string text);
    [DllImport(Gtk)] private static extern IntPtr gtk_combo_box_text_get_active_text(IntPtr combo);
    [DllImport(Gtk)] private static extern void gtk_combo_box_set_active(IntPtr combo, int index);
    [DllImport(Gtk)] private static extern IntPtr gtk_scale_new_with_range(int orientation, double min, double max, double step);
    [DllImport(Gtk)] private static extern double gtk_range_get_value(IntPtr range);
    [DllImport(Gtk)] private static extern void gtk_range_set_value(IntPtr range, double value);

    [DllImport(Gtk)] private static extern IntPtr gtk_scrolled_window_new(IntPtr hAdjustment, IntPtr vAdjustment);
    [DllImport(Gtk)] private static extern void gtk_scrolled_window_set_policy(IntPtr scrolled, int hPolicy, int vPolicy);

    [DllImport(Gtk)] private static extern IntPtr gtk_dialog_new();
    [DllImport(Gtk)] private static extern IntPtr gtk_dialog_add_button(IntPtr dialog, string text, int responseId);
    [DllImport(Gtk)] private static extern IntPtr gtk_dialog_get_content_area(IntPtr dialog);
    [DllImport(Gtk)] private static extern int gtk_dialog_run(IntPtr dialog);
    [DllImport(Gtk)] private static extern void gtk_dialog_set_default_response(IntPtr dialog, int responseId);

    [DllImport(Gtk)] private static extern IntPtr gtk_entry_new();
    [DllImport(Gtk)] private static extern IntPtr gtk_entry_get_text(IntPtr entry);
    [DllImport(Gtk)] private static extern void gtk_entry_set_text(IntPtr entry, string text);
    [DllImport(Gtk)] private static extern void gtk_entry_set_activates_default(IntPtr entry, int activates);

    [DllImport(Gtk)] private static extern IntPtr gtk_css_provider_new();
    [DllImport(Gtk)] private static extern int gtk_css_provider_load_from_data(IntPtr provider, string data, nint length, IntPtr error);
    [DllImport(Gtk)] private static extern IntPtr gtk_widget_get_style_context(IntPtr widget);
    [DllImport(Gtk)] private static extern void gtk_style_context_add_class(IntPtr context, string name);
    [DllImport(Gtk)] private static extern void gtk_style_context_add_provider_for_screen(IntPtr screen, IntPtr provider, uint priority);

    [DllImport(Gtk)] private static extern void gtk_widget_show(IntPtr widget);
    [DllImport(Gtk)] private static extern void gtk_widget_show_all(IntPtr widget);
    [DllImport(Gtk)] private static extern void gtk_widget_destroy(IntPtr widget);
    [DllImport(Gtk)] private static extern void gtk_widget_set_size_request(IntPtr widget, int width, int height);

    [DllImport(Gdk)] private static extern IntPtr gdk_screen_get_default();
    [DllImport(Gdk)] private static extern int gdk_screen_get_width(IntPtr screen);
    [DllImport(Gdk)] private static extern int gdk_screen_get_height(IntPtr screen);

    [DllImport(GObject, CharSet = CharSet.Ansi)]
    private static extern ulong g_signal_connect_data(
        IntPtr instance,
        string signal,
        IntPtr handler,
        IntPtr data,
        IntPtr destroyData,
        int connectFlags);

    [DllImport(Glib)] private static extern uint g_idle_add(IntPtr function, IntPtr data);
    [DllImport(Glib)] private static extern void g_free(IntPtr memory);
}
