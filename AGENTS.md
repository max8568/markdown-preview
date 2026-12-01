# Repository Guidelines

## Project Structure & Module Organization

- `MdPreview/`: .NET 10 Windows Forms application. `MainForm.cs` handles WebView2 integration and file operations; `wwwroot/` contains the editor, styles, and bundled rendering libraries.
- `test/`: Markdown fixtures for desktop validation.

Edit source files and treat `bin/`, `obj/`, and `dist/` as generated output. Preserve bundled third-party libraries unless updating dependencies.

## Build, Test, and Development Commands

Desktop development requires Windows, the .NET 10 SDK, and WebView2 Runtime. From the repository root:

```powershell
dotnet build MdPreview/MdPreview.csproj -c Release
dotnet run --project MdPreview -- test/sample.md
dotnet publish MdPreview -c Release -r win-x64 --self-contained false -o dist
```

These commands build, launch with a fixture, and publish the application, respectively.

## Coding Style & Naming Conventions

Use four-space indentation and PascalCase types/methods in C#. Use two spaces, camelCase functions/variables, double quotes, and semicolons in JavaScript. Format changed files only.

For new HTML, use white/cool-gray surfaces, dark-gray text, and blue links/actions. Manage colors through the `--bg`, `--surface`, `--border`, `--ink`, `--muted`, `--faint`, `--accent`, `--hover`, `--sel`, and `--font` palette; support system dark mode. Use the IBM Plex Sans/Noto Sans TC/Microsoft JhengHei stack, 15px/1.6 body text, thin borders, and 4–6px corners.

## Testing Guidelines

No automated test runner or coverage threshold is configured. Build the desktop app, then open `sample.md` and `long.md`. Check Markdown, valid/invalid Mermaid, synchronized scrolling, resizing, links, Ctrl+S, unsaved-close prompts, and preservation of UTF-8 BOM and line endings. Add descriptive `.md` fixtures for regressions.

## Commit & Pull Request Guidelines

This snapshot has no Git metadata to establish commit conventions. Use concise imperative subjects, such as `Fix preview scroll synchronization`. Keep changes focused. PRs should explain behavior, link relevant issues, list validation commands/results, and include screenshots for visual changes.
