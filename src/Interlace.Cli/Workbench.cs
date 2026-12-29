// SPDX-License-Identifier: MPL-2.0

using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Interlace.Modules;
using Interlace.UI;

namespace Interlace.Cli;

internal sealed record FormResult(bool Passed, Answer[] Answers, string? Diagnosis);
internal sealed record FormError(string Error);

[JsonSerializable(typeof(WorkbenchDescription))]
[JsonSerializable(typeof(FormResult))]
[JsonSerializable(typeof(FormError))]
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
internal partial class WorkbenchJson : JsonSerializerContext;

internal sealed class Workbench
{
    private readonly Module module;
    private readonly Dictionary<string, Function> functions;
    private Dictionary<string, FormBinding> forms;
    private readonly Designer? designer;
    private readonly bool trusted;
    private readonly Dictionary<Language, Toolchain.Runner> runners = [];
    private readonly string path = $"/{Convert.ToHexString(RandomNumberGenerator.GetBytes(24))}/";
    private readonly byte[] html;

    private Workbench(Module module, WorkbenchDescription schema, Designer? designer, bool trusted)
    {
        this.module = module;
        this.designer = designer;
        this.trusted = trusted;
        forms = Bind(schema);
        functions = module.Functions.Where(f => f.Tolerance.HasValue).ToDictionary(f => f.Name);
        string json = designer is null ? JsonSerializer.Serialize(schema, WorkbenchJson.Default.WorkbenchDescription) : "null";
        html = LocalPage.Render("Workbench", "__INTERLACE_UI__", json);
    }

    private static Dictionary<string, FormBinding> Bind(WorkbenchDescription schema) =>
        schema.Functions.ToDictionary(f => f.Name, f => new FormBinding(f));

    internal static int Run(Module module, string? layout, bool trusted, bool designer)
    {
        WorkbenchDescription schema;
        JsonElement document;
        using (var file = layout is null ? null : Program.Open(layout, ".json"))
            schema = WorkbenchDescription.Create(module, file, out document);
        var editor = designer ? new Designer(module, document, trusted) : null;
        try
        {
            return new Workbench(module, schema, editor, trusted).Serve().GetAwaiter().GetResult();
        }
        catch (HttpListenerException)
        {
            throw new InvalidDataException("Could not start the local workbench. Check loopback access and available ports.");
        }
    }

    private static HttpListener Listen(out string origin)
    {
        for (int attempt = 0; ; attempt++)
        {
            var listener = new HttpListener();
            origin = $"http://127.0.0.1:{RandomNumberGenerator.GetInt32(49152, 65536)}";
            listener.Prefixes.Add(origin + "/");
            try
            {
                listener.Start();
                return listener;
            }
            catch (HttpListenerException)
            {
                listener.Close();
                if (attempt >= 7) throw;
            }
        }
    }

    private async Task<int> Serve()
    {
        using var listener = Listen(out string origin);
        using var stop = new CancellationTokenSource();
        void EndSession(object? _, ConsoleCancelEventArgs e)
        {
            e.Cancel = true;
            stop.Cancel();
        }

        Console.CancelKeyPress += EndSession;
        try
        {
            if (designer is not null)
                Console.WriteLine(trusted ? "Designer with local execution enabled." : "Designer only. Code execution is disabled.");
            Console.WriteLine("Open this address on this computer. Keep it private.");
            Console.WriteLine(origin + path);
            Console.WriteLine("Press Ctrl+C or type stop to finish.");
            _ = Task.Run(() =>
            {
                while (Console.ReadLine() is { } line)
                    if (line == "stop")
                    {
                        stop.Cancel();
                        break;
                    }
            });

            // One invocation at a time, including the first compilation of each target.
            while (!stop.IsCancellationRequested)
            {
                var context = await listener.GetContextAsync().WaitAsync(stop.Token);
                try
                {
                    using var response = context.Response;
                    response.KeepAlive = false;
                    response.Headers["Cache-Control"] = "no-store";
                    response.Headers["Referrer-Policy"] = "no-referrer";
                    response.Headers["X-Content-Type-Options"] = "nosniff";
                    bool preview = designer is not null && context.Request.RawUrl == path + "preview";
                    string framing = preview ? "frame-ancestors 'self'" : "frame-ancestors 'none'";
                    if (designer is not null && !preview) framing += "; frame-src 'self'";
                    response.Headers["Content-Security-Policy"] = "default-src 'none'; img-src data:; style-src 'unsafe-inline'; " +
                        "script-src 'unsafe-inline'; connect-src 'self'; form-action 'none'; base-uri 'none'; " + framing;
                    byte[] data = await Handle(context.Request, response, origin, stop.Token);
                    response.ContentLength64 = data.Length;
                    await response.OutputStream.WriteAsync(data, stop.Token);
                }
                catch (Exception ex) when (ex is HttpListenerException or IOException)
                {
                    Console.Error.WriteLine("The local connection closed before the response was sent.");
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        finally
        {
            Console.CancelKeyPress -= EndSession;
            listener.Stop();
            foreach (var runner in runners.Values)
            {
                try { runner.Dispose(); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    Console.Error.WriteLine("Could not remove a temporary runner folder.");
                }
            }
        }
        return 0;
    }

    private async Task<byte[]> Handle(HttpListenerRequest request, HttpListenerResponse response, string origin,
        CancellationToken stop)
    {
        response.ContentType = "application/json; charset=utf-8";
        byte[] Error(int status, string error)
        {
            response.StatusCode = status;
            return JsonSerializer.SerializeToUtf8Bytes(new FormError(error), WorkbenchJson.Default.FormError);
        }

        if (request.RemoteEndPoint is not { } remote || !IPAddress.IsLoopback(remote.Address) ||
            "http://" + request.Headers["Host"] != origin)
            return Error(403, "Use the local workbench address.");
        if (request.RawUrl == path && request.HttpMethod == "GET")
        {
            response.ContentType = "text/html; charset=utf-8";
            return designer?.Render() ?? html;
        }
        if (designer is not null && request.RawUrl == path + "preview" && request.HttpMethod == "GET")
        {
            response.ContentType = "text/html; charset=utf-8";
            return html;
        }
        bool update = designer is not null && request.RawUrl == path + "layout";
        if (!update && request.RawUrl != path + "run") return Error(404, "Unknown workbench address.");
        if (request.HttpMethod != "POST") return Error(405, "Use the workbench controls.");
        if (request.Headers["Origin"] != origin || request.Headers["X-Interlace-Request"] != (update ? "layout" : "run"))
            return Error(403, "Open the workbench from the address in the terminal.");
        if (!update && !trusted)
            return Error(403, "This session is for design only.");
        if (!update && designer is not null && (designer.Revision is null ||
            request.Headers["X-Interlace-Revision"] != designer.Revision))
            return Error(409, "The layout changed. Refresh the preview before running.");
        if (!string.Equals(request.ContentType?.Split(';')[0].Trim(), "application/json", StringComparison.OrdinalIgnoreCase))
            return Error(415, "Use JSON for the inputs.");
        if (update && request.ContentLength64 > WorkbenchDescription.MaximumBytes)
            return Error(413, "Use a layout up to 256 KiB.");
        if (request.ContentLength64 is < 1 or > 1048576) return Error(413, "Use up to 1 MiB of input.");

        VerificationCase test;
        FormBinding binding;
        FormCall call;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            byte[] body = new byte[request.ContentLength64];
            await request.InputStream.ReadExactlyAsync(body, timeout.Token);
            if (update)
            {
                try
                {
                    var applied = designer!.Apply(body);
                    forms = Bind(applied.Schema);
                    return JsonSerializer.SerializeToUtf8Bytes(applied, DesignJson.Default.LayoutUpdate);
                }
                catch (InvalidDataException ex) { return Error(400, ex.Message); }
            }
            using var json = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 2, AllowDuplicateProperties = false });
            test = Verification.ReadCase(functions, json.RootElement, 1);
            if (test.Expected is not null) return Error(400, "Enter only the function and its arguments.");
            if (!forms.TryGetValue(test.Function.Name, out var selected))
                return Error(400, "Choose a function in this layout.");
            binding = selected;
            var inputs = test.Function.Parameters.Zip(test.Arguments).ToDictionary(p => p.First.Name, p => p.Second);
            call = binding.Begin(inputs);
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested) { return Error(408, "Input timed out."); }
        catch (Exception ex) when (ex is InvalidDataException or JsonException or InvalidOperationException)
        {
            return Error(400, "Check the function name, input types and lengths.");
        }

        try
        {
            return JsonSerializer.SerializeToUtf8Bytes(Invoke(test.Function, binding, call, stop), WorkbenchJson.Default.FormResult);
        }
        catch (InvalidDataException ex) when (!stop.IsCancellationRequested) { return Error(422, ex.Message); }
        finally { binding.Invalidate(); }
    }

    private FormResult Invoke(Function function, FormBinding binding, FormCall call, CancellationToken stop)
    {
        string input = Encode(function.Name, call.Arguments);
        var values = new Dictionary<string, object>();
        foreach (var implementation in function.Implementations)
        {
            stop.ThrowIfCancellationRequested();
            var language = implementation.Language;
            if (!runners.TryGetValue(language, out var runner))
            {
                runner = Toolchain.Build(language, Runners.EmitInteractive(module, language), stop);
                runners.Add(language, runner);
            }
            using var output = new StringReader(runner.Invoke(input, stop));
            var value = Verification.Decode(output.ReadLine(), function.Result, language, 1);
            if (output.ReadLine() is not null)
                throw new InvalidDataException("Unexpected output. Reserve stdout for Interlace.");
            values.Add(Agreement.Name(language), value);
        }

        var result = binding.Complete(call, values);
        return new FormResult(result.Accepted,
            values.Select(v => new Answer(v.Key, Verification.Display(v.Value))).ToArray(), result.Diagnosis);
    }

    private static string Encode(string function, IReadOnlyList<object> arguments)
    {
        var input = new StringBuilder(function).Append('\n');
        foreach (object argument in arguments)
        {
            input.Append(argument switch
            {
                bool flag => flag ? "F1" : "F0",
                double number => $"N{BitConverter.DoubleToUInt64Bits(number):X16}",
                string text => "T" + Convert.ToHexString(Encoding.UTF8.GetBytes(text)),
                _ => throw new InvalidDataException("Unknown argument type.")
            }).Append('\n');
        }
        return input.ToString();
    }
}
