# Roadmap

Every idea for Rewrite Wizard, whoever had it. An idea here is not a promise. Finished work moves to the [release notes](CHANGELOG.md).

## Next

- **Fixes from daily use.** Whatever turns up in daily use, each with its own test.
- **Check formatting in real apps.** Try Word, Outlook, Gmail and Google Docs, and fix what doesn't come back right.
- **ChatGPT Go.** OpenAI's newest page says that Go plans can be used in other apps, but other pages list only Plus and Pro. Check it on a real Go account. If it fails, try OpenAI's Codex command line tool, the way the app uses Claude Code.

## Before 1.0

Version 1.0 is for when the app can be trusted with the owner's own text every day. This list can still change.

- **It never damages text.** A few weeks of normal use without a correction in the wrong place.
- **It works in the real apps.** Word, WhatsApp and Gmail, including the formatting. Word and WhatsApp have only been tested in stand-ins on the build machine.
- **More everyday situations are tried out.** The owner adds them here as they come up.
- **Real answers are tested before each release.** The tests use a stand-in for Claude and ChatGPT. Real ones need API keys stored in GitHub, and cost a little each time.
- **Settings can move to another PC.** Save them to a file and open that file on the other PC.

A signed setup file, which removes the "unknown publisher" warning, is only needed if the app is shared with other people.

## Later

### Writing

- **More languages.** Pick the target language from a list when you translate.
- **Underlines in the text** for the suggestions while you write. Hard to place correctly in every app, so only once the icon works well.
- **Suggestions in more apps,** such as Outlook, Slack and Teams.

### Shortcuts and menu

- **Different actions per app,** such as a professional tone in Outlook and AI prompt in a code editor.

- **A real entry in the right-click menu,** app by app. Windows has no shared one for text, so Chrome and Edge would need a browser extension, and Word and Outlook an add-in. Ctrl + right-click covers most of this.

### Claude and ChatGPT

- **Faster answers through Claude Code.** Look for a supported way to avoid starting it for each request.
- **Cost overview.** Show roughly what API key use has cost this month.
- **Choose the model per action** from the full list, not only quick or strong.

### Setup and releases

- **Signed setup file.** Removes the unknown publisher label. This costs money or needs the Microsoft Store.
- **Move settings to another PC.** Export and import your actions and shortcuts.
- **Test with the real Claude and ChatGPT before each release.** Needs API keys stored in GitHub, and costs a little per run.

## Decided against

Nothing yet. Ideas we drop go here with the reason, so that they are not raised again.
