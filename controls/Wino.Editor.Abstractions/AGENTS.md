# Wino.Editor.Abstractions

The platform-neutral contracts between a head and its mail reader and composer: the session interfaces (`IHtmlMailReaderSession`, `IHtmlMailEditorSession`), the command contract (`IEditorCommandTarget`, `EditorCommand`, `EditorState`, the shortcut and capability models) and the reader's link event arguments. Every head implements or consumes them; all of them do it through the native mail renderer and the shared `src/Wino.Mail.Rendering`. This file is binding for `controls/Wino.Editor.Abstractions`.

## Hard stops

- **No dependency.** The project references no project and no package, and it embeds no HTML, CSS or JavaScript.
- **No engine or platform type.** A contract names what a head needs (render, get the body, execute a command), never a WebView, a native view or a renderer type.
- The root namespace is `Wino.Editor`, and every file stays at the project root; `IDE0130` fails the build on a namespace that does not match the folder.
- Some records (`EditorApplicationShortcutGesture`, the link, table and image command arguments) still carry JSON attributes from the former web bridge. Nothing serializes them now.

## Always

- A change to a contract here changes every head. Update `src/Wino.Mail.Rendering`, which every head shares, and each head's own adapter (for example `src/Wino.Mail.Linux/Rendering/LinuxEngineEditor.cs`) in the same change, including the ones you cannot build, and report those builds as pending.

## Running a change

```powershell
dotnet build controls/Wino.Editor.Abstractions/Wino.Editor.Abstractions.csproj -c Debug -p:Platform=x64
```

Then build the consumers as [controls/AGENTS.md](../AGENTS.md) describes.
