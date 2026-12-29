// SPDX-License-Identifier: MPL-2.0

using System.Text;
using Interlace.Modules;
using Interlace.UI;

internal static class UiChecks
{
    private const string Source = """
        agree difference(first: number, second: number) -> number within 1
        csharp
            return first - second;
        cpp
            return first - second;
        rust
            first - second
        end
        agree caption(style: text, label: text, visible: flag) -> text
        cpp
            return visible ? style + label : std::string{};
        rust
            if visible { style + &label } else { String::new() }
        end
        """;

    private const string Layout = """
        {"forms":[
          {"function":"difference","order":["second","first"],"columns":2,
           "inputs":[{"parameter":"second","span":2,"label":"Subtract"}]},
          {"function":"caption","inputs":[
            {"parameter":"style","control":"choice","choices":["A","B"]},
            {"parameter":"label","control":"line"},
            {"parameter":"visible","control":"toggle"}]}
        ]}
        """;

    private static WorkbenchDescription Describe(string layout = Layout)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(layout));
        return WorkbenchDescription.Create(Module.Create("Sample", 1, Source), stream);
    }

    private static Dictionary<string, object> Inputs(double first) => new()
    {
        ["second"] = 4d, ["first"] = first
    };

    private static Dictionary<string, object> Answers(double value) => new()
    {
        ["Rust"] = value, ["C++"] = value, ["C#"] = value
    };

    private static FormCompletion Compare(Dictionary<string, object> answers)
    {
        var binding = new FormBinding(Describe().Functions[0]);
        return binding.Complete(binding.Begin(Inputs(4)), answers);
    }

    internal static void Run(Action<string, Func<bool>> check)
    {
        void Reject(string name, Action action) => check(name, () =>
        {
            try { action(); }
            catch (InvalidDataException) { return true; }
            return false;
        });

        check("UI display order preserves the declaration and snapshots inputs", () =>
        {
            var form = Describe().Functions[0];
            var inputs = Inputs(9);
            var call = new FormBinding(form).Begin(inputs);
            inputs["first"] = 100d;
            return form.Order is ["second", "first"] && form.Columns == 2 &&
                form.Parameters is [{ Name: "first" }, { Name: "second", Span: 2, Label: "Subtract" }] &&
                call.Arguments is [9d, 4d];
        });

        Reject("UI hand-built descriptions cannot alias parameters", () =>
        {
            var form = Describe().Functions[0];
            _ = new FormBinding(form with { Parameters = [form.Parameters[0], form.Parameters[0]] });
        });

        Reject("UI hand-built descriptions cannot omit a language name", () =>
        {
            var form = Describe().Functions[0];
            _ = new FormBinding(form with { Languages = ["C#", " "] });
        });

        check("UI late and duplicate completions cannot replace a newer result", () =>
        {
            var binding = new FormBinding(Describe().Functions[0]);
            var older = binding.Begin(Inputs(6));
            var newer = binding.Begin(Inputs(9));
            return binding.Complete(newer, Answers(5)) is { Accepted: true, Stale: false, Diagnosis: null } &&
                binding.Complete(older, Answers(2)) is { Stale: true, Accepted: false } &&
                binding.Complete(newer, Answers(99)).Stale &&
                binding.LastAccepted is { Value: 5d, Arguments: [9d, 4d] };
        });

        check("UI invalidation retires a pending call", () =>
        {
            var binding = new FormBinding(Describe().Functions[0]);
            var pending = binding.Begin(Inputs(9));
            binding.Invalidate();
            return binding.Complete(pending, Answers(5)).Stale && binding.LastAccepted is null;
        });

        check("UI disagreement preserves the last accepted call", () =>
        {
            var binding = new FormBinding(Describe().Functions[0]);
            var accepted = binding.Complete(binding.Begin(Inputs(9)), Answers(5));
            // Each extreme is within one of the first language, but they differ by two.
            var answers = Answers(7);
            answers["C++"] = 6d;
            answers["Rust"] = 8d;
            var next = binding.Complete(binding.Begin(Inputs(11)), answers);
            return accepted.Accepted && next is { Accepted: false, Stale: false, Diagnosis.Length: > 0 } &&
                binding.LastAccepted is { Value: 5d, Arguments: [9d, 4d] };
        });

        check("UI inclusive tolerance and rounded boundary", () =>
        {
            var answers = Answers(0);
            answers["Rust"] = 1d;
            if (!Compare(answers).Accepted) return false;
            answers["C++"] = -double.Epsilon;
            return !Compare(answers).Accepted;
        });

        check("UI choice, line and toggle bind by name", () =>
        {
            var binding = new FormBinding(Describe().Functions[1]);
            var call = binding.Begin(Caption("B", "Café", true));
            var answers = new Dictionary<string, object> { ["Rust"] = "BCafé", ["C++"] = "BCafé" };
            return call.Arguments is ["B", "Café", true] && binding.Complete(call, answers).Accepted;
        });

        Reject("UI malformed JSON", () => Describe("{"));
        Reject("UI duplicate field", () => Describe(Layout.Replace("\"columns\":2", "\"columns\":1,\"columns\":2")));
        Reject("UI unknown layout field", () => Describe(Layout.Replace("\"span\"", "\"code\"")));
        Reject("UI repeated display input", () => Describe(Layout.Replace("[\"second\",\"first\"]", "[\"first\",\"first\"]")));
        Reject("UI control type mismatch", () => Describe(Layout.Replace("\"toggle\"", "\"number\"")));
        Reject("UI editing a description cannot expand a bound choice list", () =>
        {
            var form = Describe().Functions[1];
            var binding = new FormBinding(form);
            form.Parameters[0].Choices![0] = "Changed";
            binding.Begin(Caption("Changed", "ok", true));
        });

        FormBinding CaptionBinding() => new(Describe().Functions[1]);
        Reject("UI unlisted choice", () => CaptionBinding().Begin(Caption("a", "ok", true)));
        Reject("UI multiline value in a line", () => CaptionBinding().Begin(Caption("A", "a\nb", true)));
        Reject("UI incomplete Unicode", () => CaptionBinding().Begin(Caption("A", "\ud800", true)));
        Reject("UI oversized UTF-8 value", () => CaptionBinding().Begin(Caption("A", new string('雪', 1366), true)));
        Reject("UI string in a toggle", () => CaptionBinding().Begin(Caption("A", "ok", "true")));
        Reject("UI incorrect input name", () => new FormBinding(Describe().Functions[0]).Begin(
            new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase) { ["FIRST"] = 9d, ["second"] = 4d }));
        Reject("UI non-finite input", () => new FormBinding(Describe().Functions[0]).Begin(Inputs(double.NaN)));

        Reject("UI missing answer", () => Compare(new() { ["C#"] = 0d, ["C++"] = 0d }));
        Reject("UI incorrect language label", () => Compare(new(StringComparer.OrdinalIgnoreCase)
            { ["C#"] = 0d, ["C++"] = 0d, ["rust"] = 0d }));
        Reject("UI wrong answer type", () => Compare(new() { ["C#"] = "0", ["C++"] = 0d, ["Rust"] = 0d }));
        Reject("UI non-finite answer", () => Compare(Answers(double.PositiveInfinity)));
    }

    private static Dictionary<string, object> Caption(string style, string label, object visible) => new()
    {
        ["visible"] = visible, ["label"] = label, ["style"] = style
    };
}
