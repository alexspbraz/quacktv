# Translating QuackTV

Adding a language is **one file**. No programming, and no need to install anything to write it.

## Add a language

1. Open [`src/QuackTV.Core/Localization/Languages`](../src/QuackTV.Core/Localization/Languages).
2. Copy `template.json` and name the copy with your language code: `fr-FR.json`, `de-DE.json`, `es-ES.json`, `pt-BR.json`...
3. Set `"name"` to the language's name written in that language, such as `"Français (France)"`.
4. Fill in the empty strings. The text on the left is the English you are translating; write yours on the right.
5. Open a pull request.

On GitHub you can do all of this in the browser: open `template.json`, copy its contents, then use **Add file → Create new file** in the same folder. GitHub offers to open the pull request for you.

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

- **Keep `{0}`, `{1}`, `{0:N0}`** exactly. They are replaced with names and numbers; you may move them within the sentence.
- **`_` marks a keyboard shortcut letter** (Alt+letter), as in `_Save`. Put it before a letter of your word, and try not to use the same letter twice in one window.
- Keep `\n`, `…` and key names such as `Ctrl+F` as they are.
- Leave a string empty if unsure. It shows in English, so a partly finished translation is welcome.
- Keep labels short. Tabs and buttons have little room.
- Do not change the English text on the left.

## Try it before sending it

Put your file in a folder named `languages` next to `QuackTV.exe`, start the app, choose your language under **Settings → Language / Idioma**, and start it again. A file with the same code as a built-in language replaces it, so this also works for corrections.

## Checks

A pull request is checked automatically (or run `dotnet test --filter LocalizationTests`): the file must be valid JSON, be named with a real language code, contain only texts the app has, and keep every placeholder.

## Improving an existing translation

Edit the file and open a pull request. Say briefly what sounded wrong.

## For developers: adding or changing text

Write English in the code as `L.T("...")`, `L.F("... {0}", value)` or in XAML as `{l:T '...'}`. Then add the same key to `template.json` (empty) and to `pt-PT.json`. The tests fail until both match. Other languages show the English until someone translates it.
