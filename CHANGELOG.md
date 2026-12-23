# Release notes

Each release needs a section here, written in plain words. The same text appears on GitHub and in the app, under Settings > What's new.

## 0.11.0

Move the suggestions icon.

### New

- Drag the suggestions icon to another place when it is in your way, also outside the text box. Rewrite Wizard remembers the place for each app.
- To undo that, click the icon and choose "Put the icon back in its corner".

## 0.10.0

Suggestions in Word and WhatsApp.

### New

- Suggestions while you write now also work in Word and in the WhatsApp app for Windows. Tick them under Settings > Suggestions. Until you do, nothing you write there is read or sent.
- In WhatsApp, accepting a suggestion only changes the text. It never sends your message.

## 0.9.1

Suggestions go in the right place, and short lines get better ones.

### Fixed

- "Accept all" could put a correction in the wrong place on a busy web page. Rewrite Wizard now checks that the right words are selected before it changes anything, and otherwise leaves your text alone.
- A line that was checked while you were still typing it is now checked again when you go on to the next line. Before, it could keep a small "i" or a missing period.
- Rewrite Wizard now makes sure by itself that a line starts with a capital letter, because the answers sometimes left that out.
- Claude and ChatGPT think a little longer for suggestions, and get clearer instructions for short, broken sentences such as "me not understand".

## 0.9.0

See and undo one-key fixes.

### New

- After a shortcut replaces your text straight away, as Proofread does, a small notice says how many things changed. Its buttons show the changes or undo them. It goes away after a few seconds, or when you type.
- Right-click the wizard hat icon next to the clock and choose "Last change" to look at the last change later, and to copy the original text.
- You can turn the notice off under Settings > General.

### Fixed

- Proofread now also repairs broken sentences and wrong word order, as in "This bad English is." It still leaves correct sentences alone. If you changed the Proofread instruction yourself, yours stays.
- Suggestions while you write now also cover small mistakes: capital letters, missing punctuation and double spaces.
- Short lines, and lines of a single word, get suggestions too.
- The list says "Checked, no suggestions" only when your text was really checked, and "Not checked yet" before that.

## 0.8.0

Suggestions while you write.

### New

- Rewrite Wizard can check your spelling, grammar and punctuation while you write in Chrome, Edge and Notepad. An icon at the corner of the text box shows how many suggestions there are. Click it to see each one, and accept or dismiss it.
- This is off until you turn it on, under Settings > Suggestions. What you write in the apps you choose is then sent to Claude or ChatGPT when you pause, and every check counts toward your plan's limits or your API costs.
- Only paragraphs you write or change are sent. Click the icon to check text that was already there. Password fields are skipped.

## 0.7.0

The menu opens with the mouse too.

### New

- Select text, hold Ctrl and right-click it to open the Rewrite Wizard menu right there. A normal right-click still opens the app's own menu. In File Explorer and on the desktop, Ctrl + right-click works as before.
- If one of your apps needs Ctrl + right-click for something else, turn this off under Settings > General.

## 0.6.0

Replies, repeats, and a preview that shows your formatting.

### New

- A new action, "Reply", drafts an answer to the message you selected. Where it needs something only you know, it leaves a placeholder in square brackets. Copy the draft from the window. It is last in the menu, under 0.
- Press Ctrl+Shift+4 to repeat the last action on other text. You can change the shortcut under Settings > Actions. If you already use this one for something else, the new shortcut starts out empty.
- Press Ctrl+Shift+5 to select all the text where you are typing and proofread it in one go. Under Settings > Actions you can change the shortcut and choose another action, or have it open the menu.
- The preview shows bold text, links and lists. They now stay when you edit the result there, or ask for another change after an edit.

### Fixed

- Text with a list or a table lost all its formatting when it came from an app that writes HTML the short way, without the end of each item.

## 0.5.0

The app speaks Hebrew, and update checks work.

### New

- The menu, the settings and the messages can also be shown in Hebrew, laid out from right to left. Choose the language under Settings > General.
- The release notes in the app are in Hebrew too.
- Text boxes in the settings follow the direction of the language you write in.

### Fixed

- Checking for new versions could fail when many requests to GitHub came from your internet address. The app now checks in a way that has no such limit.
- When a check for new versions fails, the message gives the real reason. It used to blame the internet connection every time.

## 0.4.0

A better preview, and results that sound more like you.

### New

- The preview marks what changed: added words are underlined and removed words are crossed out. Turn off "Show changes" to edit the text.
- Ask for another change in the preview, such as "shorter" or "warmer". "Back" returns to the previous result.
- Settings has a new page, "My style". Add a few texts you wrote, and words to use or avoid, and rewrites will sound more like you. You choose which actions use it.

### Fixed

- After an update, the taskbar and the Start menu could keep showing the old icon.

## 0.3.1

A new icon.

### New

- Rewrite Wizard has a new icon: a wizard's hat on a fountain pen. Next to the clock, where icons are tiny, you see a simpler drawing of it.

## 0.3.0

ChatGPT joins Claude. Choose either one under Settings > Connection.

### New

- Use your ChatGPT plan, with no API key. Choose "Continue with ChatGPT", sign in once in your browser, and requests count toward your plan's usage.
- Use an OpenAI API key, billed per use.
- Each connection has its own choice of models. With a ChatGPT plan, the list shows what your plan offers, and "Automatic" picks for you.
- When a ChatGPT usage limit is reached, the app says so and links to your usage page.

## 0.2.0

A new look, and your formatting stays.

### New

- Choose a light theme, a dark theme, or the same as Windows, under Settings > Appearance.
- The settings have a new design, with a page for each topic.
- A "What's new" page in the settings shows the release notes of every version. New versions appear there too.
- Bold text, links, lists and fonts stay when your text is replaced, in apps that support them. You can turn this off under Settings > General.
- An About page with the version, credits, license and privacy information.
- After a translation between English and Hebrew, formatted paragraphs switch to the right direction.

## 0.1.0

The first version of Rewrite Wizard.

### New

- Select text in any app and press Ctrl+Shift+Space to open the menu.
- Ten ways to work with your text: Proofread, Rewrite, Friendly, Professional, Concise, Translate, AI prompt, Explain, Summary, and a box where you can ask for anything.
- Give any action its own shortcut. Proofread, Rewrite and Friendly start with Ctrl+Shift+1, 2 and 3.
- Proofreading replaces your text straight away. Other changes show a preview first.
- Add your own actions and edit the built-in ones.
- Connect with a Claude API key, or use your Claude subscription through Claude Code.
- Hebrew and other right-to-left text shows in the right direction.
- Whatever you had copied is still on your clipboard afterwards, images included.
- The app checks for new versions once a day and shows what changed before it installs anything.
