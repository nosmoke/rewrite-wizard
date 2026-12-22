# Roadmap

Every idea for Rewrite Wizard, whoever had it. An idea here is not a promise. Finished work moves to the [release notes](CHANGELOG.md).

## Next: 0.2.0

- **Light and dark themes.** Choose light, dark or the same as Windows in the settings. Today the app always follows Windows.
- **A more modern settings page.** A cleaner, nicer-looking design.
- **Release notes in the settings.** A "What's new" page shows the notes for every version, and the update button when a new one is ready.
- **Keep formatting.** Bold text, links and lists survive when your text is replaced. Today they are lost.
- **Fixes from daily use.** Whatever turns up while using 0.1.0, each with its own test.
- **First update from GitHub.** Check that an installed 0.1.0 finds, shows and installs 0.2.0 by itself.

## After that: 0.3.0

- **Support ChatGPT as well,** including with a ChatGPT plan and no API key:
  - **Sign in with ChatGPT:** OpenAI's own sign-in for open-source apps that run on your PC. You sign in once in the browser and requests count toward your plan. Nothing else to install, and no program to start for each request.
  - **Go:** OpenAI's newest page says that Go, Plus, Pro and Business plans can do this, but other pages list only Plus and Pro. Check it on a real Go account first. If it fails, try OpenAI's Codex command line tool, the way the app uses Claude Code.
  - **API key:** for everyone else, billed per use.

## Later

### Writing

- **Show what changed.** Mark the added and removed words in the preview.
- **Follow-up requests.** Ask for another change in the preview, such as "shorter", without starting over.
- **Draft a reply.** Select a message and get a suggested answer.
- **Your own style.** Give Claude a few samples of your writing, or words to use and avoid.
- **More languages.** Pick the target language from a list when you translate.
- **Preview for one-key fixes.** See the last proofread result and undo it from the app.

### Shortcuts and menu

- **Repeat the last action** with one shortcut.
- **Different actions per app,** such as a professional tone in Outlook and AI prompt in a code editor.
- **Hebrew menus and settings.** The app's own text is only in English today.

### Claude

- **Faster answers through Claude Code.** Look for a supported way to avoid starting it for each request.
- **Cost overview.** Show roughly what API key use has cost this month.
- **Choose the model per action** from the full list, not only quick or strong.

### Setup and releases

- **Signed setup file.** Removes the unknown publisher label. This costs money or needs the Microsoft Store.
- **Move settings to another PC.** Export and import your actions and shortcuts.
- **Test with the real Claude before each release.** Needs an API key stored in GitHub, and costs a little per run.

## Decided against

Nothing yet. Ideas we drop go here with the reason, so that they are not raised again.
