<img src="src/RewriteWizard/icon.png" width="96" alt="">

# Rewrite Wizard

Fix, rewrite and translate text in any Windows app, with your own Claude or ChatGPT account.

Select some text, press **Ctrl+Shift+Space**, and pick what you want done.

## Install

1. Download `RewriteWizard-win-Setup.exe` from the [latest release](https://github.com/nosmoke/rewrite-wizard/releases/latest).
2. Run it. No administrator rights are needed. The app isn't signed yet, so Windows may show a warning: choose **More info**, then **Run anyway**.
3. Connect Claude or ChatGPT in the window that opens.

It runs on 64-bit Windows 10 and 11.

## Connect Claude

| | Claude API key | Claude Code |
|---|---|---|
| Cost | Pay per use, billed to your Claude Console account | Counts toward your Claude plan's limits |
| Speed | Faster | Slower, because Claude Code starts for each request |
| Setup | [Create a key](https://platform.claude.com/settings/keys) and paste it in | [Install Claude Code](https://code.claude.com/docs/en/quickstart), then run `claude` once and sign in |

The Claude Code option is for your own personal use. Rewrite Wizard runs your copy of Claude Code and never sees your sign-in.

## Connect ChatGPT

| | ChatGPT plan | OpenAI API key |
|---|---|---|
| Cost | Uses the usage included in your plan or credits balance | Pay per use, billed to your OpenAI API account |
| Setup | Choose **Continue with ChatGPT** and sign in once in your browser | [Create a key](https://platform.openai.com/api-keys) and paste it in |

OpenAI decides which plans can be used in other apps, and its [help pages](https://help.openai.com) have the current list. Your plan's limits are shared with ChatGPT itself. You can see them under [Manage usage](https://chatgpt.com/settings/usage).

## Use it

| Shortcut | What it does |
|---|---|
| Ctrl+Shift+Space | Opens the menu. Press a number, use the arrow keys, or type a request. |
| Ctrl + right-click on selected text | Opens the same menu. You can turn this off in **Settings > General**. |
| Ctrl+Shift+1 | Proofread |
| Ctrl+Shift+2 | Rewrite |
| Ctrl+Shift+3 | Friendly |
| Ctrl+Shift+4 | Repeats the last action |
| Ctrl+Shift+5 | Selects all the text, as Ctrl+A does, and proofreads it. You can choose another action. |

Every keyboard shortcut can be changed in **Settings > Actions**, where you can also give the other actions a shortcut, edit their instructions and add your own. To open the settings, double-click the wizard hat icon next to the clock.

A preview marks what changed. Type a request such as "shorter" to change the result again, or turn off **Show changes** to edit it yourself. Press Ctrl+Enter to replace your text, or Escape to leave it as it was. After a replacement, Ctrl+Z brings the original back in most apps.

After a one-key fix such as Proofread, a small notice shows how many things changed, with buttons to see the changes and to undo them. To look at the last change later, or to copy the original, right-click the wizard hat icon and choose **Last change**.

### Suggestions while you write

Turn this on under **Settings > Suggestions**, and choose where: Chrome, Edge, Notepad, Word or WhatsApp. A small icon then sits at the corner of the text box you write in. A few seconds after you pause, it shows how many corrections it suggests. Click it to accept or dismiss them. If the icon is in your way, drag it to another place. That is remembered for each app.

It is off at first, because what you write in those apps is then sent without you pressing anything, and every check counts toward your plan's limits or your API costs. Only paragraphs you write or change are sent. Password fields are skipped. Pages that draw their own text, such as Google Docs, may not work. In Word, documents of more than about 100,000 characters are left alone.

### Good to know

- To answer a message, select it and choose **Reply** in the menu. The draft opens in a window, and the message stays as it was.
- To make results sound like you, add a few texts you wrote under **Settings > My style**. They are saved on your PC and sent along with the actions that use them.
- Bold text, links, lists and fonts stay when text is replaced, in apps that copy them. If the result looks wrong in one of your apps, turn this off in **Settings > General**. It also stays when you edit the result in the preview, unless the edit leaves no room for it, such as joining two paragraphs.
- The app itself can be shown in English or Hebrew: **Settings > General**.
- Apps that run as administrator can't be read.

## Updates

The app checks for new versions once a day, shows the release notes under **Settings > What's new**, and installs only when you say so. You can also right-click the wizard hat icon and choose **Check for new versions**.

## What comes next

See the [roadmap](ROADMAP.md).

## Privacy

- Text is sent only when you run an action, or in the apps you chose if you turned on suggestions, and only to the service you connected: Claude or ChatGPT. The app has no tracking and keeps no copy of your text, except the samples you add under **Settings > My style**.
- API keys are kept in Windows Credential Manager. A ChatGPT sign-in is kept in an encrypted file that only your Windows account can open.
- Your settings are in `%APPDATA%\Rewrite Wizard`.
- Anthropic's or OpenAI's own terms cover what they receive. The app asks OpenAI not to store requests for later use. Some Claude models, Claude Opus 5.6 among them, keep requests for up to 30 days.

## For developers

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```
dotnet build src/RewriteWizard
dotnet test tests/RewriteWizard.Tests
```

`tests/RewriteWizard.DesktopTests` drives the real app and is meant for the build machine.

To release a new version:

1. Set `<Version>` in `Directory.Build.props`.
2. Add a section for it to `CHANGELOG.md` and, in Hebrew, to `CHANGELOG.he.md`. The release fails without one.
3. Run the **Release** workflow on GitHub, on the `main` branch. It runs every test and stops if one fails.
4. Try the setup file from the draft release it makes, then run the **Publish** workflow with the version number. It publishes the draft and GitHub tags the version, for example `v0.1.0`. To skip the trial, tick `publish` in step 3.

Every fixed bug gets a test that would have caught it, listed in [tests/BUGS.md](tests/BUGS.md). A fix without one fails the build.

## Credits and license

Inspired by [Writing Tools](https://github.com/theJayTea/WritingTools) by Jesai Tarun and its contributors. Created by Guy Harel-Eilam, and designed and coded by Claude. Rewrite Wizard is a separate, native Windows app and is not affiliated with that project, Anthropic or OpenAI.

Licensed under the [GNU General Public License v3.0](LICENSE). The licenses of included software are in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt).
