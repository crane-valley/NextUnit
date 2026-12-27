using System.Globalization;
using System.Net;
using System.Text;
using NextUnit.Internal;

namespace NextUnit.Platform;

internal sealed partial class TestRunReport
{
    private const int MaxOtherResults = 1000;
    private const int MaxOtherUidLength = 4096;
    private readonly List<OtherResult>? _others = htmlPath is null ? null : [];

    private readonly record struct OtherResult(string? Id, bool Skipped, double? DurationMs);

    private void WriteHtml(Stream stream, bool? sessionFailed)
    {
        using var output = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true);
        var total = _passed + _failed + _errors + _skipped;
        var interrupted = _interrupted || sessionFailed is null;
        var failure = _startupFailure switch
        {
            StartupFailure.Discovery => "Test discovery",
            StartupFailure.Setup => "Session setup",
            _ when _failed + _errors > 0 => "Tests",
            _ => null
        };
        var (style, verdict) = sessionFailed == true
            ? ("bad", failure is null ? "Session teardown failed" : $"{failure} and session teardown failed")
            : failure is not null ? ("bad", $"{failure} failed")
            : interrupted ? ("warn", "Run interrupted")
            : total == 0 ? ("warn", "No results")
            : _passed == 0 ? ("warn", "All tests skipped")
            : ("good", "Tests passed");
        if (interrupted && (failure is not null || sessionFailed == true))
        {
            verdict += " (run interrupted)";
        }

        var pairMarker = _reportPairId is null
            ? ""
            : $"{Environment.NewLine}  <meta name=\"nextunit-report-pair\" content=\"{_reportPairId}\">";
        output.WriteLine($$"""
            <!doctype html>
            <html lang="en">
            <head>
              <meta charset="utf-8">
              <meta name="nextunit-shared-diagnostics" content="{{(DiagnosticPolicy.Shared ? "true" : "false")}}">{{pairMarker}}
              <meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'">
              <meta name="viewport" content="width=device-width, initial-scale=1">
              <title>{{verdict}} · NextUnit</title>
              <style>
                :root { color-scheme: light dark; --paper:#f5f7fa; --ink:#17263c; --muted:#4d6076; --panel:#fff;
                  --edge:#d6dfe9; --good:#05714d; --bad:#b3263a; --warn:#87530a; --brand:#2755bd }
                @media(prefers-color-scheme:dark) {
                  :root { --paper:#10151c; --ink:#eff5ff; --muted:#b7c4d5; --panel:#19212d; --edge:#39475b;
                    --good:#70deb0; --bad:#ff97a4; --warn:#ffc46f; --brand:#9fbfff }
                }
                * { box-sizing:border-box }
                body { margin:0; font:1rem/1.55 system-ui,sans-serif; color:var(--ink); background:var(--paper) }
                main { margin:auto; max-width:66rem; padding:2.5rem 5% }
                header { border-bottom:1px solid var(--edge); padding-bottom:1rem; margin-bottom:1.6rem }
                strong { color:var(--brand) }
                h1,h2,h3,p,dl,dd { margin:0 }
                h1 { font-size:clamp(1.9rem,6vw,3rem); letter-spacing:-.04em; line-height:1.2 }
                h2,summary { margin:2rem 0 .8rem; font-size:1.25rem; font-weight:650 }
                h3,code,pre,td:last-child { font: .94rem/1.5 ui-monospace,monospace; overflow-wrap:anywhere }
                h3 { font-weight:bold }
                bdi { white-space:pre-wrap }
                p,footer { color:var(--muted); margin:.5rem 0 }
                footer { border-top:1px solid var(--edge); padding-top:1rem; margin-top:2rem; font-size:.9rem }
                .good { color:var(--good) } .bad { color:var(--bad) } .warn { color:var(--warn) }
                dl { display:grid; grid-template-columns:repeat(4,minmax(0,1fr)); gap:.75rem; margin-top:1.5rem }
                article,dl div,table { border:1px solid var(--edge); border-radius:.6rem; background:var(--panel) }
                article,dl div { padding:1rem; margin-bottom:.8rem }
                dd { font-weight:650; font-size:1.65rem; font-variant-numeric:tabular-nums }
                pre { white-space:pre-wrap; padding:1rem; background:var(--paper); border-left:3px solid var(--bad) }
                summary { cursor:pointer }
                table { width:100%; text-align:left; border-spacing:0 }
                td,th { padding:.65rem; vertical-align:top; border-bottom:1px solid var(--edge) }
                tr:last-child td { border:0 }
                @media(max-width:34rem) {
                  dl { grid-template-columns:repeat(2,minmax(0,1fr)) }
                  td,th { padding:.4rem }
                }
                @media print { article { break-inside:avoid } }
              </style>
            </head>
            <body><main>
              <header><strong>NextUnit</strong> / Test report</header>
              <h1 class="{{style}}">{{verdict}}</h1>
              <p>{{total}} {{(total == 1 ? "result" : "results")}} recorded</p>
              <dl>
                <div><dt>Passed</dt><dd class="good">{{_passed}}</dd></div>
                <div><dt>Failed</dt><dd class="bad">{{_failed}}</dd></div>
                <div><dt>Errors</dt><dd class="bad">{{_errors}}</dd></div>
                <div><dt>Skipped</dt><dd>{{_skipped}}</dd></div>
              </dl>
            """);
        if (interrupted)
        {
            output.WriteLine("<p>Incomplete results. Check the test process exit code and session log.</p>");
        }

        if (_failures.Count != 0)
        {
            output.WriteLine("<h2>Failures and errors</h2>");
            foreach (var result in _failures)
            {
                WriteFailure(output, result);
            }

            WriteOmitted(output, _failed + _errors - _failures.Count, "failures or errors");
        }

        if (_others is { Count: > 0 })
        {
            output.WriteLine("""
                <details><summary>Passed and skipped tests</summary>
                <table><thead><tr><th>Result</th><th>Time</th><th>Test UID</th></tr></thead><tbody>
                """);
            foreach (var row in _others)
            {
                var state = row.Skipped ? "Skipped" : "Passed";
                var uid = row.Id is { } id ? $"<bdi>{Escape(id)}</bdi>" : "<em>Long UID omitted</em>";
                output.WriteLine($"<tr><td>{state}</td><td>{Time(row.DurationMs)}</td><td>{uid}</td></tr>");
            }

            output.WriteLine("</tbody></table>");
            WriteOmitted(output, _passed + _skipped - _others.Count, "passed or skipped results");
            output.WriteLine("</details>");
        }

        output.WriteLine("<footer>Check the process exit code for runner errors and minimum test counts.</footer>");
        output.WriteLine("</main></body></html>");
    }

    private static void WriteOmitted(TextWriter output, int count, string label)
    {
        if (count > 0)
        {
            output.WriteLine($"<p>{count} additional {label} omitted.</p>");
        }
    }

    private static void WriteFailure(TextWriter output, Failure result)
    {
        var outcome = result.Outcome == "failed" ? "Assertion failed" : "Error";
        output.WriteLine($"<article><p class=\"bad\">{outcome} · {Time(result.DurationMs)}</p>");
        output.WriteLine($"<h3><bdi>{Escape(result.ResultUid)}</bdi></h3>");
        if (result.File is not null && result.Line is { } line)
        {
            output.WriteLine($"<p><code><bdi>{Escape(result.File)}</bdi> · line {line + 1}</code></p>");
        }

        var type = result.ExceptionType is { } name ? Escape(name) + "\n" : "";
        output.WriteLine($"<pre dir=\"auto\">{type}{Escape(result.Message)}</pre>");
        if (result.Truncated)
        {
            output.WriteLine("<p>Message truncated.</p>");
        }

        var guidance = result.Selection switch
        {
            SelectionKind.Test or SelectionKind.KeyedRow => "Use <code>--nextunit-replay</code> with the UID above.",
            SelectionKind.Position => Escape(TestSelection.PositionAdvice),
            SelectionKind.DeferredGroup => "<code>--filter-uid</code> selects the entire deferred group.",
            _ => "No selection is available."
        };
        output.WriteLine($"<p>{guidance}</p>");
        if (result.Uid is { } uid && uid != result.ResultUid)
        {
            output.WriteLine($"<p>Selection UID <code><bdi>{Escape(uid)}</bdi></code></p>");
        }

        output.WriteLine("</article>");
    }

    private static string Time(double? ms) =>
        ms is { } value ? value.ToString("0.##", CultureInfo.InvariantCulture) + " ms" : "—";

    private static string Escape(string? value) => WebUtility.HtmlEncode(value) ?? "";
}
