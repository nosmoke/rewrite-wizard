using RewriteWizard.Core;

namespace RewriteWizard.Tests;

public class ProofreadTests
{
    private const string Before = "Correct spelling, grammar and punctuation. Change nothing else: keep the wording, tone, formatting and line breaks. "
        + "Write in the same language as the original text.";

    private static string InstructionAfterUpdate(string instruction, int version = 1)
    {
        var store = new SettingsStore(Directory.CreateTempSubdirectory().FullName);
        var settings = new AppSettings().Normalize();
        settings.Actions.Single(a => a.Id == "proofread").Instruction = instruction;
        settings.ActionsVersion = version;
        store.Save(settings);
        return store.Load().Actions.Single(a => a.Id == "proofread").Instruction;
    }

    [Fact]
    public void Proofread_also_repairs_broken_sentences_after_an_update()
    {
        var usual = DefaultActions.Create().Single(a => a.Id == "proofread").Instruction;
        Assert.Contains("word order", usual);
        Assert.DoesNotContain("keep the wording", usual);
        Assert.Equal(usual, InstructionAfterUpdate(Before));
    }

    [Fact]
    public void A_proofread_instruction_that_the_user_wrote_stays()
    {
        Assert.Equal("Only fix typos.", InstructionAfterUpdate("Only fix typos."));
        Assert.Equal(Before, InstructionAfterUpdate(Before, version: 2));
    }
}
