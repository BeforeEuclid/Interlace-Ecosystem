# Verify a module

`verify` compiles your implementations with local compilers and compares the results of each case. It accepts an editable `.interlace` file or a packed `.imodule`. Use [the complete example](../examples/cases.json) with [threshold.interlace](../examples/threshold.interlace).

**Review the entire module first.** Code runs with your permissions and can access your files and network. The CLI requires `--trust-code` on each invocation. Never run unreviewed submissions, including on a build machine with credentials.

```sh
interlace verify threshold.imodule examples/cases.json --trust-code
```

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

## Tools and results

Each target compiles once and processes its cases in order in one process. Keep your functions independent of earlier calls. Reserve stdout for the verifier.

| Target | Local tools |
| --- | --- |
| C# | .NET 10 SDK on PATH |
| C++ | C++17 with MSVC in a developer shell, Clang or GCC. Set `CXX` to an absolute compiler path without arguments to override discovery. |
| Rust | `rustc` on PATH with edition 2021 support and its platform linker |

The verifier creates a temporary directory per target. Each compiler has 60 seconds and each runner has 10 seconds. Each output stream is limited to 4 MiB. These limits do not isolate code. Interlace suppresses compiler output because diagnostics may include source. To investigate a failed build, use `emit` and compile the exported source locally.

Exit code **0** means every case passed. **1** indicates a disagreement, invalid input or a compilation or execution failure. **2** indicates incorrect command syntax or missing consent. A disagreement names the case and function. Append `--show-values` after `--trust-code` to see arguments and answers locally. Review all output before sharing.

[Back to the quick start](../README.md#one-minute-start) · [Run the regression checks](../CONTRIBUTING.md#try-a-change)
