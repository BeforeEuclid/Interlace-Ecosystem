# Design a form

Start with a module that declares at least one `agree` function. Each form calls one function. Interlace gets the inputs, result type and language names from that declaration.

With the .NET 10 SDK, run this from the source root.

```sh
dotnet run --project src/Interlace.Cli -- design examples/threshold.interlace --layout examples/inventory.json
```

With the native 0.4.0 build, open PowerShell in the folder containing the executable and run this instead.

```powershell
.\interlace.exe design examples\threshold.interlace --layout examples\inventory.json
```

Open the address in the terminal on the same computer. Keep it private. The designer runs locally in a browser. You can edit the layout without installing the three compilers or running the module. Leave out `--layout` and its filename to start with one form per agreement. A packed `.imodule` works too.

## Try a change

1. In **Forms**, select **Shortfall**. It takes the quantity in stock and the size of an order.
2. Move **Order size** above **In stock**. Drag the field, use its arrow buttons or focus the row and press **Alt+Up**. The new order applies to the screen and the Tab key. The function still receives the quantity in stock first.
3. In **Inspector**, choose **Form** and set **Columns** to **Two**. Select a field and try **Full row**. Try editing the label or unit.
4. Switch between **Desktop** and **Phone**. These are preview widths in the same browser. On a narrow window use the **Forms**, **Preview** and **Inspector** buttons to switch panels.
5. Select **Packing label**. Edit the handling choices, one per line. Remove a form to leave it out of this layout. Use **Add** to bring a function back, or **Undo** to recover your customizations.
6. Choose **Download JSON** when the layout is valid. Use **Open layout** to load the saved file into a session for the same module.

The editor keeps up to 40 undo steps in memory. A refresh loads the last layout validated by this session. Use one editor tab per session. Download a copy before stopping. A download includes layout text, parameter names and options. The source, test inputs, results and edit history stay out of the file. Review the text before you share it.

The original files stay unchanged. If the editor rejects a layout, fix the reported field or undo the edit. [Layout options and limits](verification.md#design-a-form) also apply to hand-edited JSON.

## Run the preview

Review all implementations and helpers first. **Trusted code runs with your permissions and has no sandbox.** Set up the [local compilers](verification.md#tools-and-results), save your layout and restart with `--trust-code`.

```sh
dotnet run --project src/Interlace.Cli -- design examples/threshold.interlace --layout examples/inventory.json --trust-code
```

Choose **Shortfall**. Enter 9 in stock and 10 for the order size. Press **Check order**. The three answers should be 1. Reverse the fields and run again. A layout change invalidates the previous preview revision. If a later call fails or the languages disagree, the earlier accepted answer stays paired with its inputs.

To use the saved layout on its own, replace `my-layout.json` with the path to your download.

```sh
dotnet run --project src/Interlace.Cli -- ui examples/threshold.interlace --trust-code --layout my-layout.json
```

Press **Ctrl+C** or type `stop` in the terminal to end a session. Closing a browser tab leaves the local process running.

## Use the binding in your app

Reference [Interlace.UI](../src/Interlace.UI/Interlace.UI.csproj) from a .NET 10 project. It handles layout data, input validation and agreement. Your app draws the controls and supplies the runners. The CLI uses this binding in [Workbench](../src/Interlace.Cli/Workbench.cs).

```csharp
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using Interlace.Modules;
using Interlace.UI;

public static class LayoutForms
{
    public static FormBinding OpenForm(Stream packed, Stream layout, string name)
    {
        var schema = WorkbenchDescription.Create(Module.Read(packed), layout);
        return new FormBinding(schema.Functions.Single(f => f.Name == name));
    }

    public static async Task<FormCompletion> RunAsync(
        FormBinding form,
        IReadOnlyDictionary<string, object> inputs,
        Func<IReadOnlyList<object>, Task<IReadOnlyDictionary<string, object>>> runAll)
    {
        var call = form.Begin(inputs);
        var answers = await runAll(call.Arguments);
        return form.Complete(call, answers);
    }
}
```

Keep one binding per form per view. Key inputs by exact parameter name and answers by the language labels in `FormDescription.Languages`. Use finite `double`, `bool` and `string` values. Pass `call.Arguments` to each implementation in the order supplied.

Call `form.Invalidate()` as soon as a user changes an input. Ignore a completion with `Stale` set. When `Accepted` is true, display `form.LastAccepted` with its arguments. Otherwise show `Diagnosis` alongside the earlier result. Catch `InvalidDataException` for invalid inputs or answers. Agreement checks every pair and uses the first declared implementation’s answer when all pairs pass.
