namespace RewriteWizard.Core;

[Flags]
public enum ShortcutModifiers { None = 0, Alt = 1, Ctrl = 2, Shift = 4, Win = 8 }

/// <summary>A key combination, with the Windows virtual key code of its main key.</summary>
public sealed record Shortcut(ShortcutModifiers Modifiers, int VirtualKey)
{
    private static readonly Dictionary<string, int> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Space"] = 0x20, ["Enter"] = 0x0D, ["Tab"] = 0x09, ["Backspace"] = 0x08, ["Insert"] = 0x2D,
        ["Delete"] = 0x2E, ["Home"] = 0x24, ["End"] = 0x23, ["PageUp"] = 0x21, ["PageDown"] = 0x22,
        ["Up"] = 0x26, ["Down"] = 0x28, ["Left"] = 0x25, ["Right"] = 0x27,
        [";"] = 0xBA, ["="] = 0xBB, [","] = 0xBC, ["-"] = 0xBD, ["."] = 0xBE, ["/"] = 0xBF, ["`"] = 0xC0,
        ["["] = 0xDB, ["\\"] = 0xDC, ["]"] = 0xDD, ["'"] = 0xDE,
    };

    public static bool TryParse(string? text, out Shortcut? shortcut)
    {
        shortcut = null;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var modifiers = ShortcutModifiers.None;
        int? key = null;
        foreach (var part in text.Split('+', StringSplitOptions.TrimEntries))
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl" or "control": modifiers |= ShortcutModifiers.Ctrl; continue;
                case "shift": modifiers |= ShortcutModifiers.Shift; continue;
                case "alt": modifiers |= ShortcutModifiers.Alt; continue;
                case "win" or "windows": modifiers |= ShortcutModifiers.Win; continue;
            }
            if (key is not null || KeyCode(part) is not { } code) return false;
            key = code;
        }
        if (key is null) return false;
        shortcut = new Shortcut(modifiers, key.Value);
        return shortcut.Problem is null;
    }

    /// <summary>Why this combination can't be used, or null when it can.</summary>
    public string? Problem
    {
        get
        {
            if (KeyName(VirtualKey) is null) return Tr("That key can't be used in a shortcut.");
            var functionKey = VirtualKey is >= 0x70 and <= 0x87;
            // Shift+A or A alone would block ordinary typing in every app.
            if ((Modifiers & ~ShortcutModifiers.Shift) == 0 && !functionKey) return Tr("Add Ctrl, Alt or the Windows key.");
            return Reserved.Contains(this) ? Tr("That shortcut is needed for copying, pasting or undoing.") : null;
        }
    }

    private static readonly HashSet<Shortcut> Reserved =
        [.. "CVXZYA".Select(c => new Shortcut(ShortcutModifiers.Ctrl, c)), new(ShortcutModifiers.Ctrl, 0x2D)];

    public override string ToString()
    {
        var parts = new List<string>();
        if (Modifiers.HasFlag(ShortcutModifiers.Ctrl)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(ShortcutModifiers.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(ShortcutModifiers.Shift)) parts.Add("Shift");
        if (Modifiers.HasFlag(ShortcutModifiers.Win)) parts.Add("Win");
        parts.Add(KeyName(VirtualKey) ?? $"0x{VirtualKey:X2}");
        return string.Join("+", parts);
    }

    private static int? KeyCode(string name)
    {
        if (Named.TryGetValue(name, out var code)) return code;
        if (name.Length == 1 && char.IsAsciiLetterOrDigit(name[0])) return char.ToUpperInvariant(name[0]);
        if (name.Length is 2 or 3 && name[0] is 'F' or 'f' && int.TryParse(name.AsSpan(1), out var f) && f is >= 1 and <= 24)
            return 0x6F + f;
        return null;
    }

    private static string? KeyName(int code)
    {
        if (code is >= '0' and <= '9' or >= 'A' and <= 'Z') return ((char)code).ToString();
        if (code is >= 0x70 and <= 0x87) return $"F{code - 0x6F}";
        return Named.FirstOrDefault(p => p.Value == code).Key;
    }

    /// <summary>Names that share a combination, for a warning in the settings.</summary>
    public static List<string> FindDuplicates(IEnumerable<(string Name, string Shortcut)> items) =>
        [.. items.Select(i => (i.Name, Key: TryParse(i.Shortcut, out var s) ? s : null))
            .Where(i => i.Key is not null).GroupBy(i => i.Key).Where(g => g.Count() > 1)
            .Select(g => $"{g.Key}: {string.Join(", ", g.Select(i => i.Name))}")];
}
