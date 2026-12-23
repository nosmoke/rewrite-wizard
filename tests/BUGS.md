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
| 0.9.0 | Suggestions while writing ignored double spaces. | Double_spaces_are_a_mistake |
| 0.9.0 | A short line got no suggestions when a capital letter and a period changed every word of it. | A_short_line_gets_suggestions_even_when_every_word_changes |
| 0.9.0 | A line of a single word was never checked. | A_single_word_is_checked_once_its_line_is_finished |
| 0.9.0 | The request for suggestions asked only for clear mistakes, and never mentioned capital letters or spaces. | The_request_asks_for_capitals_punctuation_and_grammar |
| 0.9.0 | Proofread left sentences with a wrong word order as they were, because it was told to keep the wording. | Proofread_also_repairs_broken_sentences_after_an_update |
| 0.9.0 | The list said "No suggestions" for text that was not checked. | It_is_known_whether_a_text_was_checked |
| 0.9.1 | A line that was checked while the user was still typing it kept that first result, with its small "i" and without a period. | A_line_that_was_checked_while_typing_is_checked_again_once_it_is_finished |
| 0.9.1 | Some lines got their spelling fixed, but still started with a small letter. | A_line_starts_with_a_capital_even_when_the_answer_does_not |
| 0.9.1 | Short broken sentences were left alone, because every request allowed the last line to stay unfinished. | Only_a_line_that_is_still_being_typed_may_stay_unfinished |
| 0.9.1 | "Accept all" put a correction in the wrong place on a busy web page, because it typed before the page had selected the words. | Accept all puts every correction in its own place, also on a busy page |
