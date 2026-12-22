# Bugs we keep testing for

Each bug gets a test that would have caught it, so that it can't come back unnoticed. These tests run on every change and before every release.

`Before 0.1.0` lists problems found in Writing Tools, the app that inspired this one.

| Fixed in | What went wrong | Test |
|---|---|---|
| Before 0.1.0 | An image on the clipboard was lost after using the app. | A direct shortcut replaces the selection and keeps an image on the clipboard |
| Before 0.1.0 | The shortcut also reached the app underneath, so Word cleared its formatting. | The other app never sees the shortcut |
| Before 0.1.0 | The app reported an old version number after a release. | The installed app has the right version |
| 0.4.0 | After an update, the taskbar kept showing the old icon. | The taskbar shows the new icon after an update |
| 0.4.0 | The same happened after running a newer setup file over an older version. | The taskbar shows the new icon after running a newer setup file |
| 0.5.0 | Checking for new versions failed, because GitHub limits requests per internet address on the address that the app used. | The installed app checks for new versions without the limited GitHub address |
| 0.5.0 | A refused check for new versions was blamed on the internet connection. | A_refused_update_check_does_not_blame_the_internet_connection |
| 0.6.0 | Text with a list or table lost its formatting when the other app left out the end tags of its items. | Formatting_stays_when_the_html_leaves_out_end_tags |
