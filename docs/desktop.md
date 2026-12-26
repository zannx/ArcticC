# Desktop windows

ArcticC 2.2 includes `std:desktop` and a host for Windows. Build the interface in
ArcticC, then let Windows handle text editing, keyboard navigation, scrolling
and clicks. The same application can replay clicks without a display on Windows
and Linux. The window runs directly from the CLI, without an IDE or local
server.

Only run **trusted projects** with `arcticc desktop`. Both windowed and
headless sessions run the interpreter with ordinary user permissions. Importing
the library only builds data. Neither `arcticc run --safe` nor the browser
playground can create native windows.

## Try the task list

From the repository or extracted CLI archive, run

~~~sh
arcticc check --strict Examples/desktop-tasks
arcticc test Examples/desktop-tasks
arcticc desktop Examples/desktop-tasks
~~~

Type a task, mark it as important and press Enter. Add another, select the
first and click **Complete selected task**. Tab moves between controls.
Enter activates the focused button or the first enabled button when editing.
Escape or the window close button exits. The sample keeps tasks in memory
until the window closes.

## Make your own window

Save the following code as `greeting.arcticc`. Start the window with
`arcticc desktop greeting.arcticc`.

~~~arcticc
import "std:desktop" as ui;

local visits = 0;

func desktop(action, fields) {
    local name = "";
    local greeting = "Welcome";
    if (action == "quit") {
        return ui.close();
    }
    if (action == "hello") {
        name = fields["name"];
        visits = visits + 1;
        greeting = $"Hello, {name}! Visit {visits}.";
    }
    return ui.window("Greetings", [
        ui.label(greeting),
        ui.input("name", "Your name", name, 80),
        ui.button("hello", "Say hello"),
        ui.button("quit", "Close")
    ]);
}
~~~

Declare one `desktop(action, fields)` function in the entry file. On startup,
`action` is an empty string and `fields` is an empty dictionary. Each button
click supplies the button ID and the current value of every editable control.
The handler returns a complete new view. Pass back any values that should
remain in the fields. Globals survive across clicks.

| Function | What it creates | Value in `fields[id]` |
| --- | --- | --- |
| `ui.label(text)` | Status text | None |
| `ui.input(id, caption, value = "", limit = 1024)` | Single-line text box | Text |
| `ui.checkbox(id, caption, checked = false)` | Toggle | String `"true"` or `"false"` |
| `ui.listbox(id, caption, items, selected = -1)` | Single-selection list of strings | Zero-based index as a string, or `"-1"` for no selection |
| `ui.button(id, caption, enabled = true)` | Click action | ID sent in `action` |
| `ui.window(title, controls)` | A vertical stack of 1–32 controls | Returns the view as JSON text |
| `ui.close()` | End of session | Returns the JSON text `null` |

Control IDs must be unique, nonempty and at most 64 characters. Each text
value fits on one line and may contain up to 1,024 UTF-16 code units.
The input limit can be set from 1 to 1,024. A list supports up to 1,000 items.
A complete JSON line has a limit of 262,144 UTF-16 code units. Keep handlers
short. Initialization and each handler receive a five-second cooperative
cancellation deadline. Blocking operations can outlast the deadline.

## Test without opening a window

On Windows with PowerShell 7, run

~~~powershell
Get-Content -Encoding utf8 Examples/desktop-tasks/events.jsonl | arcticc desktop Examples/desktop-tasks --headless
~~~

On Linux, run

~~~sh
arcticc desktop Examples/desktop-tasks --headless < Examples/desktop-tasks/events.jsonl
~~~

The host prints the initial window as one line of JSON. Send a UTF-8 JSON
object per line on standard input, for example

~~~json
{"click":"add","fields":{"task":"Preberi poročilo","urgent":"true"}}
~~~

Each click prints the new view. The optional `fields` object overrides values
from the current view. An unknown field, disabled button or invalid selection
fails before the handler runs. A close action prints `null` and exits.
The supplied replay adds two tasks, completes one and closes. The last open
view contains only `Send invoice`.

The desktop event loop belongs to `arcticc desktop`. Ordinary `run` and
`compile` execute the top-level ArcticC code only. Standalone GUI executables
and native Linux or macOS windows are outside this version. For projects
using `layout.arcticui` and `arcticc serve`, see [Desktop Designer](designer.md).
