// Drives the real app on a real Windows desktop: presses its shortcuts, and checks what lands in another window.
// Meant for a build machine. It replaces the Rewrite Wizard settings of the account it runs under.
// Usage: RewriteWizard.DesktopTests <RewriteWizard.exe> <folder for screenshots>

using System.Diagnostics;
using System.IO;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Automation;
using System.Windows.Forms;
using RewriteWizard.Core;
using RewriteWizard.DesktopTests;
using RewriteWizard.Native;
using RewriteWizard.Services;
using RewriteWizard.Tests;

if (Environment.GetEnvironmentVariable("CI") is null)
{
    Console.Error.WriteLine("Run this on a build machine only (set CI=1 to run it anyway).");
    return 2;
}

if (args is ["--stand-in", var standIn, var standInFolder]) return StandIn.Run(standIn, standInFolder);

var app = Path.GetFullPath(args[0]);
var shots = Directory.CreateDirectory(args[1]).FullName;
var failures = 0;

const int ctrl = Win32.VK_CONTROL, shift = Win32.VK_SHIFT, space = 0x20, enter = 0x0D, escape = 0x1B;

// The "other app": a plain text box in its own thread.
TextBox box = null!;
var rightClicks = 0;
var keysSeen = new System.Collections.Concurrent.ConcurrentBag<Keys>();
Form form = null!;
using var ready = new ManualResetEventSlim();
var ui = new Thread(() =>
{
    box = new TextBox { Multiline = true, Dock = DockStyle.Fill, Font = new Font("Segoe UI", 14), HideSelection = false };
    form = new Form { Text = "Another app", Width = 760, Height = 420, StartPosition = FormStartPosition.Manual, Location = new(40, 40) };
    form.Controls.Add(box);
    box.MouseDown += (_, e) => rightClicks += e.Button == MouseButtons.Right ? 1 : 0;
    box.KeyDown += (_, e) => keysSeen.Add(e.KeyData);
    form.Shown += (_, _) => ready.Set();
    Application.Run(form);
}) { IsBackground = true };
ui.SetApartmentState(ApartmentState.STA);
ui.Start();
ready.Wait();

// A stand-in for Claude Code, so that no account is needed. It marks the text and records its arguments.
var fake = Directory.CreateTempSubdirectory("fake-claude").FullName;
File.WriteAllText(Path.Combine(fake, "claude.cmd"), "@powershell -NoProfile -ExecutionPolicy Bypass -File \"%~dp0fake.ps1\" %*\r\n");
File.WriteAllText(Path.Combine(fake, "fake.ps1"), """
    [Console]::OutputEncoding = New-Object System.Text.UTF8Encoding $false
    $reader = New-Object System.IO.StreamReader([Console]::OpenStandardInput(), (New-Object System.Text.UTF8Encoding $false))
    $text = $reader.ReadToEnd()
    ($args -join '|') | Set-Content "$PSScriptRoot\args.txt"
    $body = [regex]::Match($text, '(?s)<selected_text>\n(.*)\n</selected_text>').Groups[1].Value
    [IO.File]::WriteAllText("$PSScriptRoot\input.txt", $text)
    $result = if ($body -cmatch '(?m)^(trying|I.m  not|Why am|this is a|what is it|hello|testing 123)') {
        $body.Replace('trying to', 'Trying to').Replace('to do here', 'to do here.').Replace('this is a mistake oh dear', 'This is a mistake, oh dear.').Replace('what is it', 'What is it?').Replace('hello', 'Hello.').Replace('testing 123', 'Testing 123.')
    } elseif ($body.Contains('mistke')) { $body.Replace('mistke', 'mistake') } else { "+ $body" }
    if ($body.Contains('loook')) { $result = $body.Replace('i cant loook', $(if ($text.Contains('still be typing')) { "i can't look" } else { "I can't look." })) }
    if ($body.Contains('gooood')) { $result = $body.Replace('check this', 'Check this').Replace('looks like', 'looks.').Replace('gooood plac', 'good place').Replace('stupi thing yeah', 'stupid thing, yeah').Replace('mistke', 'mistake') }
    $change = [regex]::Match($text, '(?s)<change_request>\n(.*)\n</change_request>')
    if ($change.Success) { $result = $change.Groups[1].Value + " " + [regex]::Match($text, '(?s)<previous_result>\n(.*)\n</previous_result>').Groups[1].Value }
    Start-Sleep -Milliseconds 600
    @{ is_error = $false; result = $result } | ConvertTo-Json -Compress
    """);

var store = new SettingsStore(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Rewrite Wizard"));
if (File.Exists(store.FilePath)) File.Delete(store.FilePath);
var signInFile = Path.Combine(Path.GetDirectoryName(store.FilePath)!, "chatgpt.dat");
if (File.Exists(signInFile)) File.Delete(signInFile);
using var openAi = new FakeOpenAi();
Process? running = null;

try
{
    await Check("The first start opens the settings", async () =>
    {
        Start();
        await Until(() => Title() == "Rewrite Wizard settings", 20000);
        await Task.Delay(800);
        Shot("settings-first-start");
        Stop();
    });

    store.Save(new AppSettings { SetupDone = true, Connection = ConnectionKind.ClaudeCode, Updates = UpdateMode.Manual });
    Start("--background");
    await Task.Delay(4000);

    await Check("A direct shortcut replaces the selection and keeps an image on the clipboard", async () =>
    {
        Sta(() =>
        {
            using var bitmap = new Bitmap(31, 17);
            var data = new DataObject();
            data.SetData(DataFormats.Bitmap, bitmap);
            data.SetData("RewriteWizard.Test", "kept");
            Clipboard.SetDataObject(data, copy: true);
        });
        Select("before שלום wrld after", 7, 9);
        await Press(ctrl, shift, '1');
        await Task.Delay(500);
        Shot("busy");
        await Until(() => Text() == "before + שלום wrld after", 15000);
        await Task.Delay(1200);
        Sta(() =>
        {
            Expect(Clipboard.GetImage()?.Width == 31, "the image is gone from the clipboard");
            Expect(Clipboard.TryGetData("RewriteWizard.Test", out string? kept) && kept == "kept", "custom clipboard data is gone");
        });
    });

    await Check("The menu opens, a number picks an action, and the preview replaces the text", async () =>
    {
        Select("Please fix this", 0, 15);
        await Press(ctrl, shift, space);
        await Until(() => Title() == "Rewrite Wizard", 5000);
        await Task.Delay(600);
        Shot("menu");
        await Press('2');
        await Until(() => Title() == "Rewrite", 5000);
        await Answered();
        Expect(Text() == "Please fix this", "the text changed before it was accepted");
        Shot("preview");
        await Press(ctrl, enter);
        await Until(() => Text() == "+ Please fix this", 5000);
    });

    await Check("The preview marks changes, takes a follow-up request, and can go back", async () =>
    {
        Select("Please fix this", 0, 15);
        await Press(ctrl, shift, '2');
        await Until(() => Title() == "Rewrite", 5000);
        await Answered();
        var preview = AutomationElement.FromHandle(Win32.GetForegroundWindow());
        _ = Find(preview, "Changes");
        // The box for a follow-up request has the focus, so the user can just type.
        await Press('A');
        await Press('B');
        await Press(enter);
        await Task.Delay(4000);
        Shot("preview-follow-up");
        await Press(ctrl, enter);
        await Until(() => Text() == "ab + Please fix this", 5000);

        Select("Please fix this", 0, 15);
        await Press(ctrl, shift, '2');
        await Until(() => Title() == "Rewrite", 5000);
        await Answered();
        preview = AutomationElement.FromHandle(Win32.GetForegroundWindow());
        await Press('A');
        await Press(enter);
        await Task.Delay(4000);
        Click(preview, "Back");
        await Task.Delay(300);
        ((TogglePattern)Find(preview, "ShowChanges").GetCurrentPattern(TogglePattern.Pattern)).Toggle();
        await Task.Delay(300);
        Shot("preview-plain");
        _ = Find(preview, "Text");
        await Press(ctrl, enter);
        await Until(() => Text() == "+ Please fix this", 5000);
        Expect(!store.Load().ShowChanges, "the choice to hide changes was not kept");
    });

    await Check("Writing samples go along with a rewrite, but not with a fix, and never on the command line", async () =>
    {
        Stop();
        store.Save(new AppSettings { SetupDone = true, Connection = ConnectionKind.ClaudeCode, Updates = UpdateMode.Manual, StyleSamples = "Hey team, quick one." }.Normalize());
        Start("--background");
        await Task.Delay(4000);
        Select("Please fix this", 0, 15);
        await Press(ctrl, shift, '2');
        await Until(() => Title() == "Rewrite", 5000);
        await Answered();
        await Press(escape);
        Expect(File.ReadAllText(Path.Combine(fake, "input.txt")).Contains("Hey team"), "the samples were not sent");
        Expect(!File.ReadAllText(Path.Combine(fake, "args.txt")).Contains("Hey team"), "the samples are on the command line");
        Select("Please fix this", 0, 15);
        await Press(ctrl, shift, '1');
        await Until(() => Text() == "+ Please fix this", 15000);
        Expect(!File.ReadAllText(Path.Combine(fake, "input.txt")).Contains("Hey team"), "the samples were sent with a fix");
    });

    await Check("The other app never sees the shortcut", async () =>
    {
        Select("shortcut", 0, 0);
        keysSeen.Clear();
        await Press(ctrl, shift, space);
        await Until(() => Title() == "Rewrite Wizard", 5000);
        await Press(escape);
        await Until(() => Win32.GetForegroundWindow() == Handle(), 3000);
        Expect(keysSeen.Any(), "the test did not see any keys, not even Ctrl");
        Expect(!keysSeen.Any(k => (k & Keys.KeyCode) == Keys.Space), "the other app received the shortcut");
    });

    await Check("Claude Code gets no tools and no text on its command line", () =>
    {
        var passed = File.ReadAllText(Path.Combine(fake, "args.txt"));
        Expect(passed.Contains("--tools||--safe-mode"), "unexpected arguments: " + passed);
        Expect(!passed.Contains("Please"), "the text is on the command line");
        return Task.CompletedTask;
    });

    await Check("Hebrew shows from right to left in the preview", async () =>
    {
        Select("שלום לכולם, הדוח יגיע מחר בבוקר", 0, 31);
        await Press(ctrl, shift, '2');
        await Until(() => Title() == "Rewrite", 5000);
        await Answered();
        Shot("preview-hebrew");
        Expect(TextIsOnTheRight(), "the text is on the left");
        await Press(escape);
        await Until(() => Win32.GetForegroundWindow() == Handle(), 3000);
        Expect(Text() == "שלום לכולם, הדוח יגיע מחר בבוקר", "Escape changed the text");
    });

    await Check("Nothing is pasted into a different window", async () =>
    {
        Form other = null!;
        TextBox otherBox = null!;
        Select("switch away", 0, 11);
        await Press(ctrl, shift, '1');
        await Task.Delay(700);
        form.Invoke(() =>
        {
            otherBox = new TextBox { Dock = DockStyle.Fill, Multiline = true };
            other = new Form { Text = "Different app", Location = new(500, 300), StartPosition = FormStartPosition.Manual };
            other.Controls.Add(otherBox);
            other.Show();
            other.Activate();
        });
        await Until(() => Title() == "Proofread", 15000);
        Shot("moved-away");
        Expect(Text() == "switch away", "the first window changed");
        Expect((string)form.Invoke(() => otherBox.Text) == "", "the text went to the wrong window");
        await Press(escape);
        form.Invoke(other.Close);
    });

    await Check("Without a selection, nothing changes", async () =>
    {
        Select("untouched", 0, 0);
        await Press(ctrl, shift, '1');
        await Task.Delay(3000);
        Expect(Text() == "untouched", "the text changed");
    });

    await Check("Settings open when the app is started again", async () =>
    {
        using var second = Process.Start(app);
        await Until(() => Title() == "Rewrite Wizard settings", 10000);
        await Task.Delay(500);
        // Ctrl+Tab moves to the next page.
        foreach (var page in new[] { "connection", "actions", "my-style", "suggestions", "appearance", "general", "whats-new", "about" })
        {
            Shot("settings-light-" + page);
            await Press(ctrl, 0x09);
            await Task.Delay(600);
        }
        Expect(Brightness() > 0.7, "the light theme is dark");
        await Press(escape);
    });

    await Check("The dark theme reaches the menu, the preview and the settings", async () =>
    {
        Stop();
        store.Save(new AppSettings { SetupDone = true, Connection = ConnectionKind.ClaudeCode, Updates = UpdateMode.Manual, Theme = ThemeChoice.Dark });
        Start("--background");
        await Task.Delay(4000);
        Select("Please fix this", 0, 15);
        await Press(ctrl, shift, space);
        await Until(() => Title() == "Rewrite Wizard", 5000);
        await Task.Delay(600);
        Shot("menu-dark");
        Expect(Brightness() < 0.4, "the menu is light");
        await Press('2');
        await Until(() => Title() == "Rewrite", 5000);
        await Answered();
        Shot("preview-dark");
        Expect(Brightness() < 0.4, "the preview is light");
        await Press(escape);
        using var second = Process.Start(app);
        await Until(() => Title() == "Rewrite Wizard settings", 10000);
        await Task.Delay(700);
        foreach (var page in new[] { "connection", "actions", "my-style", "suggestions", "appearance", "general", "whats-new", "about" })
        {
            Shot("settings-dark-" + page);
            Expect(Brightness() < 0.4, $"the {page} page is light");
            await Press(ctrl, 0x09);
            await Task.Delay(600);
        }
    });

    await Check("The whole app shows in Hebrew, from right to left", async () =>
    {
        Stop();
        store.Save(new AppSettings { SetupDone = true, Connection = ConnectionKind.ClaudeCode, Updates = UpdateMode.Manual, Theme = ThemeChoice.Light });
        Start("--background");
        await Task.Delay(4000);
        // The choice in the settings, and not only the settings file, turns the app around.
        using (Process.Start(app)) await Until(() => Title() == "Rewrite Wizard settings", 10000);
        await Task.Delay(700);
        var settings = AutomationElement.FromHandle(Win32.GetForegroundWindow());
        for (var i = 0; i < 5; i++) { await Press(ctrl, 0x09); await Task.Delay(300); }
        var language = Find(settings, "AppLanguage");
        ((ExpandCollapsePattern)language.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Expand();
        await Task.Delay(500);
        var hebrew = language.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, "עברית"));
        ((SelectionItemPattern)hebrew.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
        ((ExpandCollapsePattern)language.GetCurrentPattern(ExpandCollapsePattern.Pattern)).Collapse();
        Click(settings, "Save");
        await Task.Delay(1000);
        Expect(store.Load().AppLanguage == LanguageChoice.Hebrew, "the choice was not saved");
        using (Process.Start(app)) await Until(() => Title() == "הגדרות Rewrite Wizard", 10000);
        await Task.Delay(700);
        settings = AutomationElement.FromHandle(Win32.GetForegroundWindow());
        var area = settings.Current.BoundingRectangle;
        foreach (var choice in new[] { "UseKey", "UseCode", "UsePlan", "UseOpenAi" })
            Expect(Find(settings, choice).Current.BoundingRectangle.Left > area.Left + area.Width / 3, choice + " is on the left");
        foreach (var page in new[] { "connection", "actions", "my-style", "suggestions", "appearance", "general", "whats-new", "about" })
        {
            Shot("hebrew-" + page);
            await Press(ctrl, 0x09);
            await Task.Delay(600);
        }
        await Press(escape);
        Select("Please fix this", 0, 15);
        await Press(ctrl, shift, space);
        await Until(() => Title() == "Rewrite Wizard", 5000);
        await Task.Delay(600);
        Shot("hebrew-menu");
        await Press('2');
        await Until(() => Title() == "שכתוב", 5000);
        await Answered();
        Shot("hebrew-preview");
        Expect(!TextIsOnTheRight(), "English text is on the right");
        await Press(ctrl, enter);
        await Until(() => Text() == "+ Please fix this", 5000);
    });

    await Check("Bold text and links stay when a web page's text is replaced", async () =>
    {
        WebBrowser web = null!;
        Form page = null!;
        form.Invoke(() =>
        {
            web = new WebBrowser { Dock = DockStyle.Fill, DocumentText = "<html><body contenteditable='true'><p>Some <b>bold</b> text and a <a href='https://example.com/a'>link</a></p></body></html>" };
            page = new Form { Text = "Web page", Width = 700, Height = 300, StartPosition = FormStartPosition.Manual, Location = new(60, 60) };
            page.Controls.Add(web);
            page.Show();
        });
        await Until(() => (bool)form.Invoke(() => web.ReadyState == WebBrowserReadyState.Complete), 10000);
        form.Invoke(() =>
        {
            page.Activate();
            WindowTools.BringToFront(page.Handle);
            web.Focus();
            web.Document!.Body!.Focus();
            web.Document.ExecCommand("SelectAll", false, "");
        });
        await Task.Delay(500);
        await Press(ctrl, shift, '1');
        string Body() => (string)form.Invoke(() => web.Document!.Body!.InnerHtml ?? "");
        try { await Until(() => Body().Contains('+'), 15000); }
        finally { Console.WriteLine("      the page now holds: " + Body()); }
        await Task.Delay(1000);
        Expect(Body().Contains("bold</b>", StringComparison.OrdinalIgnoreCase) || Body().Contains("bold</strong>", StringComparison.OrdinalIgnoreCase), "the bold text is gone");
        Expect(Body().Contains("https://example.com/a"), "the link is gone");
        Expect(!Body().Contains("b_"), "a stand-in tag was left behind");
        form.Invoke(page.Close);
    });

    await Check("The preview shows bold text and links, and an edit there keeps them", async () =>
    {
        Stop();
        store.Save(new AppSettings { SetupDone = true, Connection = ConnectionKind.ClaudeCode, Updates = UpdateMode.Manual, Theme = ThemeChoice.Light });
        Start("--background");
        await Task.Delay(4000);
        WebBrowser web = null!;
        Form page = null!;
        form.Invoke(() =>
        {
            web = new WebBrowser { Dock = DockStyle.Fill, DocumentText = "<html><body contenteditable='true'><p>Some <b>bold</b> text and a <a href='https://example.com/a'>link</a></p><ul><li>One</li><li>Two</li></ul></body></html>" };
            page = new Form { Text = "Web page", Width = 700, Height = 300, StartPosition = FormStartPosition.Manual, Location = new(60, 60) };
            page.Controls.Add(web);
            page.Show();
        });
        await Until(() => (bool)form.Invoke(() => web.ReadyState == WebBrowserReadyState.Complete), 10000);
        form.Invoke(() =>
        {
            page.Activate();
            WindowTools.BringToFront(page.Handle);
            web.Focus();
            web.Document!.Body!.Focus();
            web.Document.ExecCommand("SelectAll", false, "");
        });
        await Task.Delay(500);
        Console.WriteLine("      the page holds: " + form.Invoke(() => web.Document!.Body!.InnerHtml));
        await Press(ctrl, shift, '2');
        await Until(() => Title() == "Rewrite", 5000);
        await Answered();
        Shot("formatted-changes");
        var preview = AutomationElement.FromHandle(Win32.GetForegroundWindow());
        ((TogglePattern)Find(preview, "ShowChanges").GetCurrentPattern(TogglePattern.Pattern)).Toggle();
        await Task.Delay(300);
        Find(preview, "Rich").SetFocus();
        await Press(ctrl, 0x23); // End
        await Press(space);
        await Press('X');
        await Press('Y');
        await Task.Delay(800);
        Shot("formatted-edit");
        await Press(ctrl, enter);
        string Body() => (string)form.Invoke(() => web.Document!.Body!.InnerHtml ?? "");
        try { await Until(() => Body().Contains("xy"), 5000); }
        finally { Console.WriteLine("      the page now holds: " + Body()); }
        await Task.Delay(1000);
        Expect(Body().Contains("bold</b>", StringComparison.OrdinalIgnoreCase) || Body().Contains("bold</strong>", StringComparison.OrdinalIgnoreCase), "the bold text is gone");
        Expect(Body().Contains("https://example.com/a"), "the link is gone");
        Expect(Body().Contains("two xy</li>", StringComparison.OrdinalIgnoreCase), "the list is gone");
        form.Invoke(page.Close);
    });

    await Check("Ctrl + right-click opens the menu on the selected text, and other clicks reach the app", async () =>
    {
        Stop();
        Start("--background");
        await Task.Delay(4000);
        Select("Please fix this", 0, 15);
        rightClicks = 0;
        await RightClick(withCtrl: true);
        await Until(() => Title() == "Rewrite Wizard", 5000);
        await Task.Delay(600);
        Shot("mouse-menu");
        Expect(rightClicks == 0, "the app underneath got the click too");
        await Press('1');
        await Until(() => Text() == "+ Please fix this", 15000);
        await Task.Delay(1200);

        await RightClick(withCtrl: false);
        await Until(() => rightClicks == 1, 3000);
        await Task.Delay(500);
        await Press(escape);

        Stop();
        store.Save(new AppSettings { SetupDone = true, Connection = ConnectionKind.ClaudeCode, Updates = UpdateMode.Manual, MouseMenu = false });
        Start("--background");
        await Task.Delay(4000);
        Select("Please fix this", 0, 15);
        await RightClick(withCtrl: true);
        await Until(() => rightClicks == 2, 3000);
        await Task.Delay(1500);
        Expect(Title() != "Rewrite Wizard", "the menu opened although it is turned off");
        await Press(escape);
        store.Save(new AppSettings { SetupDone = true, Connection = ConnectionKind.ClaudeCode, Updates = UpdateMode.Manual });
        Stop();
        Start("--background");
        await Task.Delay(4000);
    });

    var page = Path.Combine(fake, "page.html");
    File.WriteAllText(page, """
        <!doctype html><title>Page</title><body style="font:16px sans-serif">
        <textarea id=area rows=9 cols=70>Old words with a mistke.</textarea><br><input id=pass type=password size=60>
        <div id=rich contenteditable style="border:1px solid;width:600px;height:140px"><div>Some <b>bold</b> words.</div></div>
        <script>
        const f = location.hash.slice(1); setTimeout(() => document.getElementById(f).focus(), 300);
        // A page that is busy most of the time, as large mail and chat pages can be.
        if (location.search == '?busy') setInterval(() => { const end = performance.now() + 250; while (performance.now() < end); }, 260);
        if (f == 'rich') setInterval(() => document.title = document.getElementById(f).innerHTML, 100);
        </script>
        """);
    var note = Path.Combine(fake, "note.txt");
    var sent = Path.Combine(fake, "input.txt");
    var browsers = new[]
    {
        ("chrome", @"C:\Program Files\Google\Chrome\Application\chrome.exe"), ("msedge", @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"),
    };

    AutomationElement? Overlay(string title) => AutomationElement.RootElement.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.NameProperty, title));
    string IconText() => Overlay("Rewrite Wizard suggestions") is { } icon ? Find(icon, "Open").Current.Name : "";
    string Written()
    {
        if (!AutomationElement.FocusedElement.TryGetCurrentPattern(TextPattern.Pattern, out var pattern)) return "";
        var text = ((TextPattern)pattern).DocumentRange.GetText(-1);
        return text.ReplaceLineEndings("\n").Replace('\u00A0', ' ').Trim();
    }
    async Task ClickAt(AutomationElement element)
    {
        var area = element.Current.BoundingRectangle;
        Cursor.Position = new Point((int)(area.Left + area.Width / 2), (int)(area.Top + area.Height / 2));
        await Task.Delay(100);
        Native.mouse_event(0x0002, 0, 0, 0, 0);
        Native.mouse_event(0x0004, 0, 0, 0, 0);
        await Task.Delay(500);
    }
    async Task Open(string program, string place, string query = "")
    {
        // Each start gets its own profile, so that no earlier window takes over.
        Process.Start(program == "notepad" ? new ProcessStartInfo("notepad.exe", $"\"{note}\"") : new ProcessStartInfo(browsers.First(b => b.Item1 == program).Item2,
            $"--user-data-dir=\"{Path.Combine(fake, Path.GetRandomFileName())}\" --no-first-run --no-default-browser-check --disable-sync --window-position=20,20 --window-size=900,650 \"file:///{page.Replace('\\', '/')}{query}#{place}\""));
        await Task.Delay(6000);
    }
    void CloseAll(string program)
    {
        foreach (var process in Process.GetProcessesByName(program))
            try { process.Kill(); } catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }
    var suggesting = new AppSettings { SetupDone = true, Connection = ConnectionKind.ClaudeCode, Updates = UpdateMode.Manual, Theme = ThemeChoice.Light, Suggestions = true };

    foreach (var program in new[] { "chrome", "msedge", "notepad" })
    {
        await Check($"Suggestions appear while writing in {program}, and accepting one changes only that word", async () =>
        {
            Stop();
            store.Save(suggesting);
            Start("--background");
            File.WriteAllText(note, "Old words with a mistke.");
            File.Delete(sent);
            await Open(program, "area");
            try
            {
                await Until(() => IconText() == "Click to check this text", 8000);
                Expect(!File.Exists(sent), "text that was already there was sent");
                await Press(ctrl, 0x23); // End
                await Press(enter);
                Win32.SendText("New line with a mistke and mistke.");
                await Until(() => IconText() == "2 suggestions", 15000);
                Expect(!File.ReadAllText(sent).Contains("Old words"), "a paragraph that did not change was sent");
                Shot($"suggest-{program}");
                await ClickAt(Find(Overlay("Rewrite Wizard suggestions")!, "Open"));
                Shot($"suggest-{program}-list");
                var list = Overlay("Suggestions") ?? throw new InvalidOperationException("the list did not open");
                var accept = list.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, "Accept: mistake"));
                Expect(accept.Count == 2, $"the list has {accept.Count} suggestions");
                File.Delete(sent);
                await ClickAt(accept[1]);
                await Until(() => Written() == "Old words with a mistke.\nNew line with a mistke and mistake.", 5000);
                await Until(() => IconText() == "1 suggestion", 5000);
                await Task.Delay(3000);
                Expect(!File.Exists(sent), "the corrected paragraph was sent again");
                await ClickAt(Find(Overlay("Suggestions")!, "CheckAll"));
                await Until(() => IconText() == "2 suggestions", 15000);
                await Task.Delay(500); // The list grows, which moves its buttons.
                await ClickAt(Find(Overlay("Suggestions")!, "All"));
                await Until(() => Written() == "Old words with a mistake.\nNew line with a mistake and mistake.", 5000);
                await Until(() => IconText() == "Checked, no suggestions", 5000);
                Shot($"suggest-{program}-done");
            }
            finally
            {
                Shot($"suggest-{program}-end");
                try { Console.WriteLine($"      the icon says: {IconText()}, the text is: {Written().Replace("\n", " / ")}"); }
                finally { CloseAll(program); }
            }
            await Until(() => Overlay("Rewrite Wizard suggestions") is not { Current.IsOffscreen: false }, 5000);
        });
    }

    await Check("Suggestions keep bold text on a web page", async () =>
    {
        await Open("chrome", "rich");
        try
        {
            await Press(ctrl, 0x23);
            await Press(enter);
            Win32.SendText("New line with a mistke.");
            await Until(() => IconText() == "1 suggestion", 15000);
            await ClickAt(Find(Overlay("Rewrite Wizard suggestions")!, "Open"));
            await ClickAt(Overlay("Suggestions")!.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, "Accept: mistake")));
            await Until(() => Title().StartsWith("<div>Some <b>bold</b> words.</div><div>New line with a mistake.</div>"), 5000);
        }
        finally
        {
            Console.WriteLine("      the page now holds: " + Title());
            CloseAll("chrome");
        }
    });

    await Check("Capitals, punctuation and double spaces get suggestions in a list of short lines", async () =>
    {
        await Open("chrome", "rich");
        try
        {
            await Press(ctrl, 0x23);
            foreach (var line in new[] { "trying to write something here.", "I'm  not sure yet what to do here", "Why am I here?", "this is a mistake oh dear", "what is it", "hello", "testing 123" })
            {
                await Press(enter);
                Win32.SendText(line);
            }
            await Press(enter);
            Console.WriteLine("      the text was read as: " + Written().Replace("\n", " / "));
            // Every line can take its own few seconds.
            await Until(() => IconText().EndsWith(" suggestions") && char.IsDigit(IconText()[0]), 15000);
            await Task.Delay(8000);
            await ClickAt(Find(Overlay("Rewrite Wizard suggestions")!, "Open"));
            Shot("suggest-small-mistakes");
            Console.WriteLine("      the icon says: " + IconText());
            await ClickAt(Find(Overlay("Suggestions")!, "All"));
            await Until(() => Written() == "Some bold words.\nTrying to write something here.\nI'm not sure yet what to do here.\nWhy am I here?\nThis is a mistake, oh dear.\nWhat is it?\nHello.\nTesting 123.", 20000);
        }
        finally
        {
            Shot("suggest-small-mistakes-end");
            Console.WriteLine("      the text is now: " + Written().Replace("\n", " / "));
            CloseAll("chrome");
        }
    });

    await Check("A line that was checked while typing is checked again after Enter", async () =>
    {
        await Open("chrome", "rich");
        try
        {
            await Press(ctrl, 0x23);
            await Press(enter);
            Win32.SendText("i cant loook");
            await Until(() => IconText().EndsWith("suggestion"), 15000);
            File.Delete(sent);
            await Press(enter);
            await Until(() => File.Exists(sent), 15000);
            await Task.Delay(3000);
            await ClickAt(Find(Overlay("Rewrite Wizard suggestions")!, "Open"));
            await ClickAt(Overlay("Suggestions")!.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, "Accept: I can't look.")));
            await Until(() => Written() == "Some bold words.\nI can't look.", 5000);
        }
        finally
        {
            Console.WriteLine("      the text is now: " + Written().Replace("\n", " / "));
            CloseAll("chrome");
        }
    });

    await Check("Accept all puts every correction in its own place, also on a busy page", async () =>
    {
        Stop();
        store.Save(suggesting);
        Start("--background");
        foreach (var query in new[] { "", "?busy", "?busy" })
        {
            await Open("chrome", "rich", query);
            try
            {
                await Until(() => IconText() == "Click to check this text", 15000);
                await Press(ctrl, 0x23);
                foreach (var line in new[] { "check this out and see how it looks like", "Where I am is not a gooood plac so please help me with this stupi thing yeah?" })
                {
                    await Press(enter);
                    Win32.SendText(line);
                }
                await Until(() => IconText().EndsWith(" suggestions") && char.IsDigit(IconText()[0]), 20000);
                await Task.Delay(6000);
                await ClickAt(Find(Overlay("Rewrite Wizard suggestions")!, "Open"));
                await ClickAt(Find(Overlay("Suggestions")!, "All"));
                await Until(() => Written() == "Some bold words.\nCheck this out and see how it looks.\nWhere I am is not a good place so please help me with this stupid thing, yeah?", 20000);
            }
            finally
            {
                Console.WriteLine("      the text is now: " + Written().Replace("\n", " / "));
                CloseAll("chrome");
            }
        }
    });

    foreach (var program in new[] { StandIn.Word, StandIn.Word, StandIn.Word, StandIn.WhatsApp, StandIn.WhatsApp })
    {
        var chat = program == StandIn.WhatsApp;
        await Check($"Suggestions work in a window like {(chat ? "WhatsApp's, and never send the message" : "Word's")}", async () =>
        {
            Stop();
            store.Save(new AppSettings { SetupDone = true, Connection = ConnectionKind.ClaudeCode, Updates = UpdateMode.Manual, Theme = ThemeChoice.Light, Suggestions = true, SuggestIn = [program] });
            Start("--background");
            File.Delete(sent);
            using var other = StandIn.Start(program, fake);
            try
            {
                await Until(() => IconText() == "Not checked yet", 20000);
                await Task.Delay(1000);
                async Task NextLine()
                {
                    if (chat) await Press(shift, enter);
                    else await Press(enter);
                }
                // The first key in a new window loads the input system there, which can mix up keys that come right after it.
                await Press('A');
                await Task.Delay(500);
                await Press(0x08);
                await Task.Delay(500);
                Win32.SendText("check this out and see how it looks like");
                await NextLine();
                Win32.SendText("Where I am is not a gooood plac so please help me with this stupi thing yeah?");
                await NextLine();
                Win32.SendText("New line with a mistke.");
                await Until(() => IconText().EndsWith(" suggestions") && char.IsDigit(IconText()[0]), 20000);
                await Task.Delay(3000);
                await ClickAt(Find(Overlay("Rewrite Wizard suggestions")!, "Open"));
                Shot("suggest-" + program);
                await ClickAt(Overlay("Suggestions")!.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.NameProperty, "Accept: Check")));
                await Until(() => Written().StartsWith("Check this out and see how it looks like\n"), 5000);
                await ClickAt(Find(Overlay("Suggestions")!, "All"));
                await Until(() => Written() == "Check this out and see how it looks.\nWhere I am is not a good place so please help me with this stupid thing, yeah?\nNew line with a mistake.", 20000);
                await Until(() => IconText() == "Checked, no suggestions", 8000);
                if (!chat) return;
                Expect(Title() == "sent 0", "the message was sent");
                await Press(enter);
                await Until(() => Title() == "sent 1", 3000);
            }
            finally
            {
                Shot($"suggest-{program}-end");
                if (other.HasExited) Console.WriteLine($"      the window closed with code {other.ExitCode}");
                Console.WriteLine($"      the icon says: {IconText()}, the title is: {Title()}, the text is: {Written().Replace("\n", " / ")}");
                try { other.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            }
        });
    }

    await Check("The suggestions icon can be dragged, stays there after a restart, and can be put back", async () =>
    {
        async Task Restart(bool fresh)
        {
            Stop();
            if (fresh) store.Save(suggesting);
            Start("--background");
            await Task.Delay(2000);
        }
        System.Windows.Point Middle()
        {
            var area = Overlay("Rewrite Wizard suggestions")!.Current.BoundingRectangle;
            return new(area.Left + area.Width / 2, area.Top + area.Height / 2);
        }
        void ExpectAt(System.Windows.Point place, string problem) => Expect((Middle() - place).Length < 4, $"{problem}: it is at {Middle()} and not at {place}");

        await Restart(fresh: true);
        await Open("chrome", "area");
        try
        {
            await Until(() => IconText() == "Click to check this text", 15000);
            var before = Middle();
            var text = Written();
            Cursor.Position = new Point((int)before.X, (int)before.Y);
            await Task.Delay(200);
            Native.mouse_event(0x0002, 0, 0, 0, 0);
            for (var step = 1; step <= 10; step++)
            {
                Cursor.Position = new Point((int)before.X - 20 * step, (int)before.Y + 12 * step);
                await Task.Delay(60);
            }
            Native.mouse_event(0x0004, 0, 0, 0, 0);
            await Task.Delay(1000);
            var after = new System.Windows.Point((int)before.X - 200, (int)before.Y + 120);
            ExpectAt(after, "the icon did not stay where it was dropped");
            Expect(Overlay("Suggestions") is null, "dragging also opened the list");
            Expect(Written() == text && IconText() == "Click to check this text", "dragging took the focus from the text box");
            Shot("icon-moved");

            await Restart(fresh: false);
            await Until(() => IconText() != "", 15000);
            await Task.Delay(500);
            ExpectAt(after, "the place was forgotten");

            await ClickAt(Find(Overlay("Rewrite Wizard suggestions")!, "Open"));
            Shot("icon-put-back");
            await ClickAt(Find(Overlay("Suggestions")!, "PutBack"));
            await Task.Delay(700);
            ExpectAt(before, "the icon did not go back");
            Expect(store.Load().IconPlaces.Count == 0, "the place is still saved");
        }
        finally { CloseAll("chrome"); }
    });

    await Check("Passwords are never sent, and nothing is sent while suggestions are off", async () =>
    {
        File.Delete(sent);
        await Open("chrome", "pass");
        try
        {
            Win32.SendText("my secret words with a mistke");
            await Task.Delay(6000);
            Expect(IconText() == "" && !File.Exists(sent), "a password was read");
        }
        finally { CloseAll("chrome"); }
        Stop();
        store.Save(new AppSettings { SetupDone = true, Connection = ConnectionKind.ClaudeCode, Updates = UpdateMode.Manual });
        Start("--background");
        await Open("notepad", "");
        try
        {
            await Press(ctrl, 0x23);
            Win32.SendText(" More words with a mistke.");
            await Task.Delay(6000);
            Expect(IconText() == "" && !File.Exists(sent), "text was read while suggestions are off");
        }
        finally { CloseAll("notepad"); }
    });

    await Check("A one-key fix says what changed, and can be undone or looked at", async () =>
    {
        const string notice = "Rewrite Wizard is done";
        Stop();
        store.Save(new AppSettings { SetupDone = true, Connection = ConnectionKind.ClaudeCode, Updates = UpdateMode.Manual, Theme = ThemeChoice.Light });
        Start("--background");
        await Task.Delay(4000);

        async Task Fix()
        {
            Select("Please fix this", 0, 15);
            await Press(ctrl, shift, '1');
            await Until(() => Text() == "+ Please fix this", 15000);
            await Until(() => Overlay(notice) is not null, 3000);
            await Task.Delay(400);
        }

        await Fix();
        Shot("done-notice");
        Expect(Find(Overlay(notice)!, "Label").Current.Name == "Proofread: 1 change", "the notice says: " + Find(Overlay(notice)!, "Label").Current.Name);
        await ClickAt(Find(Overlay(notice)!, "Undo"));
        await Until(() => Text() == "Please fix this", 3000);
        Expect(Overlay(notice) is null, "the notice stayed after undoing");

        await Fix();
        await ClickAt(Find(Overlay(notice)!, "See"));
        await Until(() => Title() == "Proofread", 3000);
        await Task.Delay(500);
        Shot("done-changes");
        var window = AutomationElement.FromHandle(Win32.GetForegroundWindow());
        _ = Find(window, "Changes");
        await ClickAt(Find(window, "Undo"));
        await Until(() => Text() == "Please fix this", 3000);

        // After typing, undoing would take away what was typed.
        await Fix();
        await Press('A');
        await Until(() => Overlay(notice) is null, 2000);

        store.Save(new AppSettings { SetupDone = true, Connection = ConnectionKind.ClaudeCode, Updates = UpdateMode.Manual, ShowFixes = false });
        Stop();
        Start("--background");
        await Task.Delay(4000);
        Select("Please fix this", 0, 15);
        await Press(ctrl, shift, '1');
        await Until(() => Text() == "+ Please fix this", 15000);
        await Task.Delay(2000);
        Expect(Overlay(notice) is null, "the notice appeared although it is turned off");
    });

    await Check("One shortcut selects all the text and runs an action on it", async () =>
    {
        Stop();
        Start("--background");
        await Task.Delay(4000);
        // Only the cursor is in the text. Nothing is selected.
        Select("first and second", 5, 0);
        await Press(ctrl, shift, '5');
        await Until(() => Text() == "+ first and second", 15000);
        await Task.Delay(1200);
    });

    await Check("One shortcut repeats the last action on new text", async () =>
    {
        Stop();
        Start("--background");
        await Task.Delay(4000);
        Select("nothing yet", 0, 11);
        await Press(ctrl, shift, '4');
        await Task.Delay(2500);
        Expect(Text() == "nothing yet", "something ran before there was a last action");
        Select("first", 0, 5);
        await Press(ctrl, shift, '1');
        await Until(() => Text() == "+ first", 15000);
        await Task.Delay(1200);
        Select("second", 0, 6);
        await Press(ctrl, shift, '4');
        await Until(() => Text() == "+ second", 15000);
        await Task.Delay(1200);
    });

    await Check("A reply is drafted next to the message, which stays as it was", async () =>
    {
        Select("Can we meet on Monday?", 0, 22);
        await Press(ctrl, shift, space);
        await Until(() => Title() == "Rewrite Wizard", 5000);
        await Task.Delay(600);
        Shot("menu-reply");
        await Press('0');
        await Until(() => Title() == "Reply", 5000);
        await Answered();
        Shot("reply");
        Expect(File.ReadAllText(Path.Combine(fake, "input.txt")).Contains("Draft a short reply"), "the reply was not asked for");
        await Press(ctrl, enter);
        await Task.Delay(500);
        Expect(Title() == "Reply" && Text() == "Can we meet on Monday?", "the message was replaced");
        await Press(escape);
    });

    await Check("The key vault stores and deletes", () =>
    {
        const string target = "RewriteWizard:Test";
        KeyVault.Write("sk-test-ש", target);
        Expect(KeyVault.Read(target) == "sk-test-ש", "the key came back different");
        KeyVault.Delete(target);
        Expect(KeyVault.Read(target) is null, "the key is still there");
        return Task.CompletedTask;
    });

    await Check("Signing in with ChatGPT in the browser works, and ChatGPT then answers", async () =>
    {
        Stop();
        store.Save(new AppSettings { SetupDone = true, Connection = ConnectionKind.ChatGptPlan, Updates = UpdateMode.Manual, Theme = ThemeChoice.Light });
        Start("--background");
        await Task.Delay(4000);
        using var second = Process.Start(app);
        await Until(() => Title() == "Rewrite Wizard settings", 10000);
        await Task.Delay(700);
        Shot("chatgpt-signed-out");
        var settings = AutomationElement.FromHandle(Win32.GetForegroundWindow());
        Click(settings, "SignIn");
        // The real browser opens, goes through the stand-in sign-in page and comes back.
        await Until(() => Find(settings, "PlanStatus").Current.Name.Contains("Using ChatGPT plan"), 60000);
        await Until(() => Title() == "Rewrite Wizard settings", 5000);
        await Task.Delay(1500);
        Shot("chatgpt-connected");
        Expect(Find(settings, "PlanStatus").Current.Name.Contains("someone@example.com"), "the account is not shown");
        Click(settings, "GotIt");
        var stored = System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(signInFile));
        Expect(!stored.Contains("refresh-") && !stored.Contains("someone@"), "the sign-in is stored in plain text");
        Click(settings, "Save");
        await Task.Delay(1000);
        Select("before hello after", 7, 5);
        await Press(ctrl, shift, '1');
        await Until(() => Text() == "before GPT hello after", 15000);
    });

    await Check("The ChatGPT sign-in survives a restart, and a reached limit links to the usage page", async () =>
    {
        Stop();
        Start("--background");
        await Task.Delay(4000);
        Select("again hello", 6, 5);
        await Press(ctrl, shift, '1');
        await Until(() => Text() == "again GPT hello", 15000);
        (openAi.ApiStatus, openAi.ApiBody) = (429, """{"error":{"code":"subscription_sharing_usage_limit_exceeded"}}""");
        Select("limit", 0, 5);
        await Press(ctrl, shift, '2');
        await Until(() => Title() == "Rewrite", 5000);
        await Task.Delay(2500);
        Shot("chatgpt-limit");
        var preview = AutomationElement.FromHandle(Win32.GetForegroundWindow());
        Expect(Find(preview, "Note").Current.Name.Contains("Usage limit reached"), "the limit is not explained");
        _ = Find(preview, "Usage");
        await Press(escape);
        openAi.ApiBody = null;
    });

    await Check("Signing out of ChatGPT forgets the sign-in, also in the dark theme", async () =>
    {
        Stop();
        store.Save(new AppSettings { SetupDone = true, Connection = ConnectionKind.ChatGptPlan, Updates = UpdateMode.Manual, Theme = ThemeChoice.Dark });
        Start("--background");
        await Task.Delay(4000);
        using var second = Process.Start(app);
        await Until(() => Title() == "Rewrite Wizard settings", 10000);
        await Task.Delay(700);
        var settings = AutomationElement.FromHandle(Win32.GetForegroundWindow());
        Click(settings, "SignOut");
        await Until(() => Find(settings, "PlanStatus").Current.Name == "Signed out.", 15000);
        Expect(openAi.Count("/revoke") == 1, "OpenAI was not told");
        _ = Find(settings, "SignIn");
        await Task.Delay(300);
        Shot("chatgpt-signed-out-dark");
        await Press(escape);
    });
}
finally
{
    Stop();
    Directory.Delete(fake, true);
}
Console.WriteLine(failures == 0 ? "All desktop checks passed." : $"{failures} desktop checks failed.");
return failures == 0 ? 0 : 1;

async Task Check(string name, Func<Task> run)
{
    // For repeating a few checks while working on them.
    if (Environment.GetEnvironmentVariable("ONLY") is { Length: > 0 } only && !only.Split((char)124).Any(name.Contains)) return;
    try
    {
        await run();
        Console.WriteLine("PASS  " + name);
    }
    catch (Exception e)
    {
        failures++;
        Shot("failed-" + failures);
        Console.WriteLine($"FAIL  {name}: {e.Message} (in front: \"{Title()}\", text: \"{Text()}\")");
    }
}

void Start(string arguments = "")
{
    var info = new ProcessStartInfo(app, arguments) { UseShellExecute = false };
    info.Environment["PATH"] = fake + ";" + Environment.GetEnvironmentVariable("PATH");
    info.Environment["REWRITE_WIZARD_TEST_SERVER"] = openAi.Address;
    running = Process.Start(info);
}

void Stop()
{
    if (running is { HasExited: false }) running.Kill(true);
    running?.WaitForExit();
    running = null;
}

// Waits for the answer in the preview, which takes longer the first time that Claude Code starts.
async Task Answered()
{
    await Task.Delay(500);
    var preview = AutomationElement.FromHandle(Win32.GetForegroundWindow());
    await Until(() => Find(preview, "Copy").Current.IsEnabled, 20000);
    await Task.Delay(500);
}

AutomationElement Find(AutomationElement window, string id) =>
    window.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, id))
    ?? throw new InvalidOperationException($"\"{id}\" is not on the screen");

void Click(AutomationElement window, string id) => ((InvokePattern)Find(window, id).GetCurrentPattern(InvokePattern.Pattern)).Invoke();

nint Handle() => (nint)form.Invoke(() => form.Handle);
string Text() => (string)form.Invoke(() => box.Text);

void Select(string text, int start, int length)
{
    form.Invoke(() =>
    {
        box.Text = text;
        box.Select(start, length);
        form.Activate();
        WindowTools.BringToFront(form.Handle);
        box.Focus();
        // Near the text, where the menu should appear.
        Cursor.Position = form.PointToScreen(new Point(120, 60));
    });
    Thread.Sleep(400);
}

async Task Press(params int[] keys)
{
    foreach (var key in keys) { Win32.SendKeys((key, false)); await Task.Delay(30); }
    foreach (var key in keys.Reverse()) { Win32.SendKeys((key, true)); await Task.Delay(30); }
}

async Task RightClick(bool withCtrl)
{
    if (withCtrl) Win32.SendKeys((ctrl, false));
    await Task.Delay(50);
    Native.mouse_event(0x0008, 0, 0, 0, 0);
    await Task.Delay(50);
    Native.mouse_event(0x0010, 0, 0, 0, 0);
    await Task.Delay(50);
    if (withCtrl) Win32.SendKeys((ctrl, true));
}

string Title()
{
    var title = new System.Text.StringBuilder(200);
    _ = Native.GetWindowText(Win32.GetForegroundWindow(), title, 200);
    return title.ToString();
}

async Task Until(Func<bool> condition, int limit)
{
    for (var waited = 0; !condition(); waited += 100)
    {
        if (waited >= limit) throw new TimeoutException("nothing happened in time");
        await Task.Delay(100);
    }
}

void Expect(bool condition, string problem)
{
    if (!condition) throw new InvalidOperationException(problem);
}

// Compares how much dark text there is in the left and right half of the first line in the preview.
bool TextIsOnTheRight()
{
    Native.GetWindowRect(Win32.GetForegroundWindow(), out var area);
    int width = area.Right - area.Left - 100, left = 0, right = 0;
    using var bitmap = new Bitmap(width, 30);
    using (var graphics = Graphics.FromImage(bitmap)) graphics.CopyFromScreen(area.Left + 40, area.Top + 48, 0, 0, bitmap.Size);
    for (var x = 0; x < width; x++)
        for (var y = 0; y < bitmap.Height; y++)
            if (bitmap.GetPixel(x, y).GetBrightness() < 0.4) _ = x < width / 2 ? left++ : right++;
    return right > left;
}

// The average brightness of the window in front, from 0 to 1.
double Brightness()
{
    Native.GetWindowRect(Win32.GetForegroundWindow(), out var area);
    using var bitmap = new Bitmap(area.Right - area.Left, area.Bottom - area.Top);
    using (var graphics = Graphics.FromImage(bitmap)) graphics.CopyFromScreen(area.Left, area.Top, 0, 0, bitmap.Size);
    double sum = 0;
    var count = 0;
    for (var x = 5; x < bitmap.Width; x += 9)
        for (var y = 5; y < bitmap.Height; y += 9, count++) sum += bitmap.GetPixel(x, y).GetBrightness();
    return sum / count;
}

void Sta(Action action)
{
    Exception? error = null;
    var thread = new Thread(() => { try { action(); } catch (Exception e) { error = e; } });
    thread.SetApartmentState(ApartmentState.STA);
    thread.Start();
    thread.Join();
    if (error is not null) throw new InvalidOperationException(error.Message, error);
}

void Shot(string name)
{
    try
    {
        var area = Screen.PrimaryScreen!.Bounds;
        using var bitmap = new Bitmap(area.Width, area.Height);
        using (var graphics = Graphics.FromImage(bitmap)) graphics.CopyFromScreen(area.Location, Point.Empty, area.Size);
        bitmap.Save(Path.Combine(shots, name + ".png"), ImageFormat.Png);
    }
    catch (Exception e) { Console.WriteLine($"      no screenshot of {name}: {e.Message}"); }
}

internal static class Native
{
    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    public static extern int GetWindowText(nint window, System.Text.StringBuilder text, int size);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    public static extern bool GetWindowRect(nint window, out Rect area);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    public static extern void mouse_event(uint flags, uint x, uint y, uint data, nint extra);
    public struct Rect { public int Left, Top, Right, Bottom; }
}
