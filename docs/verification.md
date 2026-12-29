# Verify a module

`verify` compiles your implementations with local compilers and compares the results of each case. It accepts an editable `.interlace` file or a packed `.imodule`. Use [the complete example](../examples/cases.json) with [threshold.interlace](../examples/threshold.interlace).

**Review the entire module first.** Code runs with your permissions and can access your files and network. The CLI requires `--trust-code` on each invocation. Never run unreviewed submissions, including on a build machine with credentials.

```sh
interlace verify threshold.imodule examples/cases.json --trust-code
```

## Workbench

Start a local session with `interlace ui path/to/your.imodule --trust-code`. You can also pass an editable `.interlace` file. Both `ui` and `verify` run code with your permissions. Review every implementation and helper first. Use functions without side effects. Interlace cannot undo a file write or a network request.

1. Open the printed address in a browser on the same computer. Keep this address private. Anyone on that computer with the full address can use the form while the session is open.
2. Pick an `agree` function. Enter numbers using a decimal point, choose true or false for flags, or enter text. Use the arrow keys in the list and **Ctrl+Enter** to run from an input (**⌘+Return** on Mac).
3. Check the results. Every pair must agree within the displayed tolerance. Workbench uses the first declared implementation for the accepted result. If the next call fails, the earlier result stays marked with its original inputs. Use **Use these inputs** to bring them back.
4. Stop with **Ctrl+C** or type `stop` in the terminal. Closing the tab leaves the session running. Restart after editing your module. Reloading the page clears drafts and accepted answers.

The CLI reads one module at startup and serves a Graphite page over loopback. The page sends function names and typed inputs to that session. The source and compilers stay in the local process and its temporary build folders. A language compiles on first use. Each run starts a fresh process for each selected implementation. Closing the session normally removes those builds.

## Design a form

Pair the same module with different layouts. Use the [visual designer](designer.md) or save this as `stock.json` in the repository root.

```json
{
  "title": "Inventory",
  "forms": [
    {
      "function": "ready",
      "title": "Check an order",
      "action": "Check stock",
      "output": "Ready to ship",
      "inputs": [
        { "parameter": "count", "label": "In stock", "unit": "items" },
        { "parameter": "minimum", "label": "Order size", "unit": "items" }
      ]
    }
  ]
}
```

Run `interlace ui examples/threshold.interlace --trust-code --layout stock.json` with the CLI on your path. This session offers only `ready`. The [full inventory layout](../examples/inventory.json) also shows the quantity needed and previews a text label.

- List the forms in navigation order. Each `function` must match a different `agree` name exactly. All implementations and helpers in the module still need review.
- Each entry in `inputs` customizes an existing `parameter`. Omitted inputs retain their original controls. The function declaration sets the argument order.
- Use `control` to choose `text` (multiline), `line` or `choice` for a text input. A choice needs a `choices` array of distinct strings. A flag accepts `flag` (two radio buttons) or `toggle` (checkbox). A `number` can show a `unit`. The unit is a label and never converts or rounds a value.
- Set `columns` to 1 or 2 on the form. In a two-column form, give an input `"span": 2` to use the whole row. Narrow screens stack the fields.
- To set display and tab order, add `"order": ["minimum", "count"]` to the form. Include every parameter once. Calls keep the original argument order.
- You can add a `hint` to a form or an input. Each layout is a UTF-8 JSON file up to 256 KiB. Unknown fields and duplicate names are rejected. Restart Workbench after editing the file.

Layout text must fit on one line and contain at least one visible character. Titles, input labels and output labels allow up to 96 Unicode scalar values. Action labels allow 48, units 24 and hints 256. A menu can have 1 to 64 choices of up to 128 scalar values each.

## Cases

Write a UTF-8 JSON array. For a module containing only `agree ready(count: number, minimum: number) -> flag`, a boundary test could look like this.

```json
[
  { "function": "ready", "args": [9, 10], "expected": false },
  { "function": "ready", "args": [10, 10], "expected": true },
  { "function": "ready", "args": [11, 10] }
]
```

- Cover every `agree` function at least once. Each case calls all of its implementations with arguments in declaration order. Single-language `fn` functions may serve as helpers.
- Without `expected`, the implementations only have to agree with each other. Give an independent expected answer to catch a shared mistake. A successful run covers only the inputs you tested.
- Use JSON strings for `text`, booleans for `flag` and finite binary64 values for `number`. Strings compare exactly, with no normalization. C++ strings must contain valid UTF-8.
- Numeric answers, including any expected answer, must fit within the declared absolute tolerance. For `within 0.1`, answers of 0, 0.09 and 0.18 fail because the extremes differ by 0.18. The default tolerance is zero.
- Provide 1 to 2,048 cases in a file up to 1 MiB. A text input or expected string may contain up to 4,096 UTF-8 bytes. Duplicate and unknown fields are rejected.

## Explore and replay

These options require Interlace 0.3.0. Use `--explore` only on reviewed functions that can safely handle other inputs, including zero and empty text. Each extra case changes one argument. Interlace tries matching another numeric argument, midpoints between supplied numbers, adjacent floating-point values, both signs of zero, flipped flags, empty strings and Unicode text.

```sh
interlace verify examples/threshold.interlace examples/cases.json --trust-code --explore 24 --save-cases replay.json --report results.html
interlace verify examples/threshold.interlace replay.json --trust-code
```

The budget is a maximum of 1 to 512 extra cases. Interlace shares it across functions and distinct starting inputs. It skips duplicates and limits the extra input data to an estimated 256 KiB, with 2,048 total cases. A run can add fewer cases than requested. The console gives the actual count.

The saved JSON contains **all inputs and supplied expected answers in plain text**, even with values hidden in the report. Interlace writes it before compiling so you can replay an interrupted run. Use a new filename. A replay over 1 MiB is rejected. Explored cases have no expected answer. Add one you know independently to turn a discovery into a lasting regression test.

Open the HTML file locally with JavaScript enabled. Search by function, filter failures and follow a changed input back to its original case. By default, the report includes names, versions when comparing, and the reason for each disagreement. Add `--show-values` to include inputs, answers and numeric tolerances in the report. Review it before sharing. A compiler or runner error stops verification before the HTML is written.

When a case fails with values visible, choose **Make a regression test**. Check which answer is correct before choosing it. Copy the JSON case into your existing array or download a new file. The download includes the chosen case and the first supplied case for every other function so you can run it immediately. Keep your complete test suite.

## Compare two versions

Two implementations can agree on the same wrong answer. Pack a known version, change the source and pack its replacement with a higher version. Review both versions before running this command.

```sh
interlace verify threshold-v2.imodule examples/cases.json --trust-code --baseline threshold-v1.imodule --explore 24 --report comparison.html
```

Interlace checks update compatibility first. For each `agree` in the new version it runs every available implementation from both versions, including an earlier single-language `fn`. New functions run only in the new version. At least one function must be shared. The same cases run in the same order for each matching implementation.

Every pair of numeric answers must satisfy the **new** tolerance. Tightening it may expose a disagreement between two older implementations. A change can be intentional. Check the expected result before deciding which code to keep. A pass says only that the tested inputs agreed within the specified limits.

## Tools and results

Each target compiles once per version and processes its cases in order in one process. Keep your functions independent of earlier calls. Reserve stdout for the verifier.

| Target | Local tools |
| --- | --- |
| C# | .NET 10 SDK on PATH |
| C++ | C++17 with MSVC in a developer shell, Clang or GCC. Set `CXX` to an absolute compiler path without arguments to override discovery. |
| Rust | `rustc` on PATH with edition 2021 support and its platform linker |

The verifier creates a temporary directory per target. Each compiler has 60 seconds and each runner has 10 seconds. Each output stream is limited to 4 MiB. These limits do not isolate code. Interlace suppresses compiler output because diagnostics may include source. To investigate a failed build, use `emit` and compile the exported source locally.

Exit code **0** means every case passed. **1** indicates a disagreement, invalid input or a compilation or execution failure. **2** indicates incorrect command syntax or missing consent. A disagreement names the case and function. Append `--show-values` after `--trust-code` to see arguments and answers locally. Review all output before sharing.

[Back to the quick start](../README.md#one-minute-start) · [Run the regression checks](../CONTRIBUTING.md#try-a-change)
