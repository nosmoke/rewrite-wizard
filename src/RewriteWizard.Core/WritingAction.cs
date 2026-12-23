namespace RewriteWizard.Core;

/// <summary>What happens with the answer.</summary>
public enum OutputMode
{
    /// <summary>Paste it over the selection straight away.</summary>
    Replace,
    /// <summary>Show it first, and paste it when the user accepts.</summary>
    Preview,
    /// <summary>Only show it. The original text is never touched.</summary>
    Window,
}

public enum ModelChoice { Quick, Strong }

public sealed class WritingAction
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string Instruction { get; set; } = "";
    public OutputMode Output { get; set; } = OutputMode.Preview;
    public ModelChoice Model { get; set; } = ModelChoice.Strong;
    /// <summary>For example "Ctrl+Shift+1", or empty for none.</summary>
    public string Shortcut { get; set; } = "";
    public bool Enabled { get; set; } = true;
    /// <summary>Whether the result should sound like the user. Null in files from before 0.4.0.</summary>
    public bool? MyStyle { get; set; }

    public WritingAction Clone() => (WritingAction)MemberwiseClone();
}

public static class DefaultActions
{
    public const string AskId = "ask";
    public const string ReplyId = "reply";
    public const string ProofreadId = "proofread";

    private const string KeepLanguage = "Write in the same language as the original text.";

    /// <summary>The usual text before 0.9.0. It kept the wording so strictly that broken sentences stayed broken.</summary>
    internal const string OldProofread = "Correct spelling, grammar and punctuation. Change nothing else: keep the wording, tone, formatting "
        + "and line breaks. " + KeepLanguage;

    public static List<WritingAction> Create() =>
    [
        new()
        {
            Id = "proofread", Name = "Proofread", Shortcut = "Ctrl+Shift+1",
            Output = OutputMode.Replace, Model = ModelChoice.Quick,
            Instruction = "Correct every mistake in spelling, grammar, word order, punctuation, capital letters and spaces. Where a "
                + "sentence is broken, repair it with as few changes as possible, also when that means moving, adding or replacing "
                + "words. Leave sentences that are already correct exactly as they are, and keep the meaning, tone, formatting and "
                + $"line breaks. {KeepLanguage}",
        },
        new()
        {
            Id = "rewrite", Name = "Rewrite", Shortcut = "Ctrl+Shift+2",
            Instruction = "Rewrite the text so that it reads clearly and naturally. Keep the meaning, the facts, the "
                + $"level of formality and roughly the same length. {KeepLanguage}",
        },
        new()
        {
            Id = "friendly", Name = "Friendly", Shortcut = "Ctrl+Shift+3",
            Instruction = $"Rewrite the text in a warm, friendly tone. Keep the meaning and all facts. {KeepLanguage}",
        },
        new()
        {
            Id = "professional", Name = "Professional",
            Instruction = "Rewrite the text in a professional tone that suits a work email. Keep the meaning and all "
                + $"facts, and avoid stiff or inflated wording. {KeepLanguage}",
        },
        new()
        {
            Id = "concise", Name = "Concise",
            Instruction = "Shorten the text. Remove repetition and filler, and keep every fact, request and decision. "
                + KeepLanguage,
        },
        new()
        {
            Id = "translate", Name = "Translate",
            Instruction = "If the text is mainly in {language1}, translate it into {language2}. Otherwise translate it "
                + "into {language1}. The result should read as if a native speaker wrote it. Keep names, numbers, "
                + "links, formatting and line breaks.",
        },
        new()
        {
            Id = "ai-prompt", Name = "AI prompt",
            Instruction = "Turn the text into a clear prompt for an AI agent. State the goal first, then the context, "
                + "the requirements and limits, and what a finished result looks like. Use short sections or a list "
                + "only where they help. Keep every requirement from the original and do not invent new ones. Where "
                + "something important is missing, tell the agent to ask about it. Do not carry out the task "
                + $"yourself. {KeepLanguage}",
        },
        new()
        {
            Id = "explain", Name = "Explain", Output = OutputMode.Window,
            Instruction = "Explain what the text means in simple words, including any jargon. Be brief. "
                + "Use plain text without Markdown. " + KeepLanguage,
        },
        new()
        {
            Id = "summary", Name = "Summary", Output = OutputMode.Window,
            Instruction = "Summarize the text. Start with the main point, then the details that matter. Use plain "
                + "text without Markdown. " + KeepLanguage,
        },
        // Last, so that the others keep their numbers in the menu.
        new()
        {
            Id = ReplyId, Name = "Reply", Output = OutputMode.Window,
            Instruction = "Draft a short reply to the message. Answer every question and request in it. Where the answer "
                + "depends on something that only the user knows, put a short placeholder in square brackets, such as "
                + "[date]. Match the message's level of formality. Use plain text without Markdown. Write in the same "
                + "language as the message.",
        },
    ];

    /// <summary>The action to run when the user repeats the last one, with any changes made to it in the settings since.</summary>
    public static WritingAction Again(WritingAction last, IEnumerable<WritingAction> actions, bool hasText) =>
        last.Id == AskId ? Ask(last.Instruction, hasText) : actions.FirstOrDefault(a => a.Id == last.Id) ?? last;

    /// <summary>Fixing mistakes, translating and explaining stay neutral. Everything else can sound like the user.</summary>
    public static bool UsesStyle(string id) => id is not ("proofread" or "translate" or "ai-prompt" or "explain" or "summary");

    /// <summary>Shows the built-in actions in the app's language. A name that the user chose stays.</summary>
    public static void TranslateNames(IEnumerable<WritingAction> actions, bool hebrew)
    {
        var names = Create().ToDictionary(a => a.Id, a => a.Name);
        foreach (var action in actions)
        {
            if (names.TryGetValue(action.Id, out var name) && (action.Name == name || action.Name == Texts.Translate(true, name)))
                action.Name = Texts.Translate(hebrew, name);
        }
    }

    /// <summary>The free-text request typed in the menu. It is not stored in the settings.</summary>
    public static WritingAction Ask(string request, bool hasText) => new()
    {
        Id = AskId, Name = Tr("Ask anything"), Instruction = request, MyStyle = true,
        Output = hasText ? OutputMode.Preview : OutputMode.Window,
    };
}
