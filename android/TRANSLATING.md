# Add a language

This page is about the Android app; Windows and Linux share [their own](../windows/docs/TRANSLATING.md). You need one file and no programming.

1. Copy [`docs/translation-template.json`](docs/translation-template.json) to
   `android/app/src/main/assets/lang/<code>.json`. The code is the usual language tag: `es-ES`, `fr-FR`, `de-DE`, `pt-BR`,
   or just `it`.
2. Set `"_name"` to the language's own name, for example `"Español (España)"`.
3. Fill in the text on the right-hand side. Never change the left-hand side: it is how the app finds your translation.
4. Open a pull request.

On GitHub you can do all of this in the browser: open the template, copy it, then use **Add file → Create new file**
in `android/app/src/main/assets/lang/`. GitHub offers to open the pull request for you.

The app finds the new file by itself and lists it under **Settings → Language**.

## Rules

- Keep every `%s`. It is replaced by a number or a name, and there must be as many as in the English. You may move it
  within the sentence.
- `\n` is a line break.
- Keep the symbols at the start of some entries (`▶ ✎ ＋ ◀ ▼`).
- Leave names such as QuackTV, FFmpeg, M3U, XMLTV and DRM as they are.
- Text you leave as `""` shows in English, so a partial translation is welcome.
- Keep it short. Menu entries and buttons have little room, especially on a TV.
- Write plainly, the way you would say it.

[`pt-PT.json`](app/src/main/assets/lang/pt-PT.json) is a complete example.

## The check

Every pull request runs automatically and fails if a file is not valid JSON, has no `_name`, contains text the app
does not use, or loses a `%s`. To run it yourself, from the `android` folder: `./gradlew :core:test`.

## For maintainers: adding new text to the app

Wrap it in `tr("...")`, add the Portuguese to `pt-PT.json`, then run `python tools/translation-template.py` from the `android` folder. The tests
fail until all three agree. Other languages show the new text in English until someone translates it.
