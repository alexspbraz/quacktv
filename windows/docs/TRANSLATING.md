# Translating QuackTV

This page covers the Windows and Linux apps, which share their translations; Android has [its own](../../android/TRANSLATING.md). A language is one file. You don't need to program, or to install anything to write it.

## Add a language

1. Open [`shared/QuackTV.Core/Localization/Languages`](../../shared/QuackTV.Core/Localization/Languages).
2. Copy `template.json` and name the copy with your language code, such as `fr-FR.json`, `de-DE.json`, `es-ES.json` or `pt-BR.json`.
3. Set `"name"` to the language's own name, such as `"Français (France)"`.
4. Fill in the empty strings. The left side is the English text; write your translation on the right.
5. Open a pull request.

You can do all of this on GitHub in your browser. Open `template.json`, copy it, then use **Add file** and **Create new file** in the same folder. GitHub then offers to open the pull request.

```json
{
  "name": "Français (France)",
  "strings": {
    "Add playlist": "Ajouter une liste",
    "{0:N0} channels": "{0:N0} chaînes"
  }
}
```

## Rules

- Keep `{0}`, `{1}` and `{0:N0}` exactly as written. They are replaced with names and numbers, and you can move them within the sentence.
- `_` marks a keyboard shortcut letter (Alt and that letter), as in `_Save`. Put it before a letter of your word, and try not to use one letter twice in the same window.
- Keep `\n`, `…` and key names such as `Ctrl+F`.
- If you're unsure of a line, leave it empty. It shows in English, and a partly finished translation is welcome.
- Keep labels short. Tabs and buttons have little room.
- Don't change the English on the left.

## Try it first

Put your file in a folder called `languages` beside `QuackTV.exe`. Start the app, choose your language under **Settings**, **Language / Idioma**, then start the app again. A file with the same code as a built-in language replaces it, so you can test corrections this way too.

## Checks

GitHub checks each pull request. The file must be valid JSON, be named with a real language code, contain only text the app has, and keep every placeholder. To run the same check yourself: `dotnet test --filter LocalizationTests`.

## Fixing a translation

Edit the file and open a pull request. Say briefly what sounded wrong.

## For developers

Write English in code as `L.T("...")` or `L.F("... {0}", value)`, and in XAML as `{l:T '...'}`. Add the same key to `template.json` (left empty) and to `pt-PT.json`. The tests fail until both match. Other languages show the English until someone translates it.
