using System.Diagnostics;
using System.Text.Json;

namespace LearnStack.Tests.Integration.TenancyIdentity;

/// <summary>Private bounded pipe to one owned native Next process; no credentials in argv or results.</summary>
internal sealed class BffNativeDriver : IAsyncDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly string[] InvitationBrowserWitnesses = ["script", "noScript", "exactOrigin", "networkPrivateFree", "browserPrivateFree", "historyPrivateFree"];
    private static readonly string[] ErrorStages = (new[] { "input", "input-issuer", "input-api", "input-secrets", "input-sites", "setup", "compile", "build", "start", "command", "request", "request-deadline", "request-connect", "request-tls", "request-socket", "response-json", "cleanup", "privacy", "native-stop",
                     "cleanup-cdp", "cleanup-disconnect", "cleanup-browser-wait", "cleanup-browser-stop", "cleanup-browser-forced", "cleanup-browser-exit", "cleanup-browser-signal", "cleanup-native-shutdown", "cleanup-native-wait", "cleanup-native-stop", "cleanup-native-forced", "cleanup-owner", "cleanup-native-exit", "cleanup-native-signal",
                     "browser-administration-pages", "browser-data-requests", "browser-retained-activity", "browser-no-script",
                         "browser-custom-field-exact-text", "browser-profile-cancel-navigation",
                         "browser-custom-field-author-boolean", "browser-custom-field-author-number", "browser-custom-field-author-enum", "browser-custom-field-own-consent", "browser-custom-field-retirement", "browser-custom-field-no-script",
                     "browser-no-script-hidden-render", "browser-no-script-missing-form", "browser-no-script-invisible-form", "browser-no-script-native-buttons", "browser-no-script-native-profile-form",
                     "browser-no-script-anonymous", "browser-no-script-signin", "browser-no-script-confirm", "browser-no-script-select", "browser-no-script-controls", "browser-no-script-submit", "browser-no-script-origin", "browser-no-script-result", "browser-no-script-cache", "browser-no-script-saved", "browser-no-script-privacy", "browser-no-script-signout", "browser-no-script-headers", "browser-launch", "browser-anonymous", "browser-signin-document", "browser-submit", "browser-entry-confirmation", "browser-origin-null", "browser-origin-absent", "browser-origin-other", "browser-storage", "browser-extension", "browser-logout-submit", "browser-logout-origin", "browser-logout-origin-null", "browser-logout-origin-other", "browser-logout-response", "browser-logout-location", "browser-logout-navigation", "browser-logout-cookie-header", "browser-logout-cookie", "browser-back-revalidation", "browser-history-setup", "browser-history-revalidation", "browser-headers",
                     "browser-invitation-capture", "browser-invitation-noscript", "browser-invitation-origin", "browser-invitation-confirm", "browser-invitation-history", "browser-invitation-cancel",
                     "browser-download-page", "browser-download-interruption", "browser-download-observe",
                     "browser-download-rejected", "browser-download-first-name", "browser-download-first-url", "browser-download-restart", "browser-download-digest",
                     "browser-executable", "browser-spawn", "browser-devtools", "browser-devtools-inactive",
                     "browser-devtools-unreadable", "browser-devtools-missing", "browser-devtools-empty", "browser-devtools-malformed",
                     "browser-not-live", "browser-connect", "browser-context" }
                 .Concat(new[] { "browser-callback-", "browser-authorize-", "browser-logout-status-" }
                     .SelectMany(prefix => new[] { "0", "200", "303", "400", "403", "404", "429", "503", "other" }.Select(code => prefix + code)))
                 .Concat(new[] { "progress", "status", "cache", "wrapper", "heading", "view", "alert", "observer", "private-output" }
                     .Select(reason => "browser-administration-counter-" + reason))).ToArray();
    private readonly Process _child;
    private readonly CancellationTokenSource _deadline = new(TimeSpan.FromMinutes(4));
    private readonly Task<string?> _errors;
    private readonly string _temporaryRoot = Directory.CreateTempSubdirectory("learnstack-bff-driver-").FullName;
    private Task? _disposal;
    private bool _complete;
    private int _expectedExit;
    private string? _shutdownDiagnostic;
    private string? _browserObservation;
    private Exception? _failure;
    private readonly bool _browserCounter;

    private BffNativeDriver(string root, bool browser = false, bool counter = false, bool heldBuild = false,
        bool unavailablePageCounter = false)
    {
        _browserCounter = browser && counter;
        var start = new ProcessStartInfo("node")
        {
            WorkingDirectory = root,
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
        };
        start.ArgumentList.Add(Path.Combine(root, "frontend/apps/web/scripts/" + (browser ? "verify-bff-browser.mjs" : "verify-bff-session.mjs")));
        if (counter) start.ArgumentList.Add(browser ? "--without-history" : "--without-successful-native-stop");
        if (unavailablePageCounter) start.ArgumentList.Add("--without-ready-pages");
        if (heldBuild) start.ArgumentList.Add("--hold-build");
        start.Environment.Clear();
        start.Environment["PATH"] = Environment.GetEnvironmentVariable("PATH");
        start.Environment["NODE_TLS_REJECT_UNAUTHORIZED"] = "1";
        foreach (var key in new[] { "TMPDIR", "TMP", "TEMP" }) start.Environment[key] = _temporaryRoot;
        _child = new() { StartInfo = start };
        try
        {
            if (!_child.Start()) throw new InvalidOperationException();
        }
        catch
        {
            _deadline.Dispose();
            _child.Dispose();
            RemoveEmptyTemporaryRoot();
            throw new InvalidOperationException("BFF native fixture could not start.");
        }
        _errors = ReadErrorsAsync(_child.StandardError, CancellationToken.None);
    }

    internal string TemporaryRoot => _temporaryRoot;

    internal static async Task<BffNativeDriver> StartAsync(string root, object configuration, bool shutdownCounter = false, bool heldBuild = false,
        Action? secondaryCleanupFailure = null)
    {
        var driver = new BffNativeDriver(root, counter: shutdownCounter, heldBuild: heldBuild);
        try
        {
            await driver.WriteAsync(configuration);
            await driver.ReadAsync(heldBuild ? "held-build" : "ready");
            return driver;
        }
        catch (Exception error) when (Catchable(error))
        {
            try { await driver.DisposeStrictAsync(); }
            catch (Exception cleanup) when (Catchable(cleanup))
            {
                try { secondaryCleanupFailure?.Invoke(); }
                catch (Exception observation) when (Catchable(observation)) { }
            }
            throw;
        }
    }

    internal static async Task<BffBrowserReceipt> BrowserAsync(string root, object configuration, bool counter,
        Action? secondaryCleanupFailure = null, bool unavailablePageCounter = false)
    {
        if (counter && unavailablePageCounter)
            throw new InvalidOperationException("BFF browser counters require separate closed modes.");
        var driver = new BffNativeDriver(root, browser: true, counter: counter,
            unavailablePageCounter: unavailablePageCounter);
        var bodyFailed = false;
        try { return await ReadBrowserAsync(driver, configuration, counter, unavailablePageCounter); }
        catch (Exception error) when (Catchable(error)) { bodyFailed = true; throw; }
        finally
        {
            // Always attempt actual disposal. A second cleanup error must not
            // replace the first failure; cleanup-only failure still propagates.
            try { await driver.DisposeStrictAsync(); }
            catch (Exception error) when (bodyFailed && Catchable(error))
            {
                try { secondaryCleanupFailure?.Invoke(); }
                catch (Exception observation) when (Catchable(observation)) { }
            }
        }
    }

    private static bool Catchable(Exception error) => error.GetType() != typeof(OutOfMemoryException)
        && error.GetType() != typeof(StackOverflowException);

    private static async Task<BffBrowserReceipt> ReadBrowserAsync(BffNativeDriver driver, object configuration, bool counter,
        bool unavailablePageCounter)
    {
        await driver.WriteAsync(configuration);
        var reply = await driver.ReadAsync("browser_result");
        driver._child.StandardInput.Close();
        await driver._child.WaitForExitAsync(driver._deadline.Token);
        await driver.AssertOutputEndedAsync();
        var rejected = counter || unavailablePageCounter;
        var expected = counter ? "rejected_history" : unavailablePageCounter ? "rejected_pages" : "passed";
        var properties = string.Join(',', reply.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
        if (properties != (rejected ? "hosts,outcome,phase,protocol,version,witness"
            : "administrationPages,dataRequestHosts,disabledPreferenceChoices,hosts,naturalRestores,noScriptHosts,outcome,phase,protocol,retainedActivityHosts,version"))
            throw new InvalidOperationException("BFF browser fixture receipt has an invalid closed shape.");
        var version = reply.GetProperty("version").GetString();
        driver._expectedExit = rejected ? 1 : 0;
        if (reply.GetProperty("outcome").GetString() != expected || reply.GetProperty("hosts").GetInt32() != 2
            || version is null || version.Length > 32 || !System.Text.RegularExpressions.Regex.IsMatch(version, @"^\d+(?:\.\d+){1,3}$")
            || driver._child.ExitCode != driver._expectedExit || await driver._errors is not null)
            throw new InvalidOperationException("BFF browser fixture lacks its complete positive/counter witness.");
        var restores = rejected ? 0 : reply.GetProperty("naturalRestores").GetInt32();
        if (restores is < 0 or > 32) throw new InvalidOperationException("BFF browser restore count is outside its bound.");
        if (!rejected && (reply.GetProperty("administrationPages").GetInt32() != 10
            || reply.GetProperty("dataRequestHosts").GetInt32() != 2
            || reply.GetProperty("retainedActivityHosts").GetInt32() != 2
            || reply.GetProperty("noScriptHosts").GetInt32() != 2
            || reply.GetProperty("disabledPreferenceChoices").GetInt32() != 1))
            throw new InvalidOperationException("BFF browser fixture lacks both hosts' complete page/no-script witnesses.");
        driver._complete = true;
        var witness = rejected ? reply.GetProperty("witness").GetString() : null;
        if (counter && witness is not ("natural_back" or "persisted_event"))
            throw new InvalidOperationException("BFF browser counter has no closed restoration witness.");
        if (unavailablePageCounter && witness != "unavailable_view")
            throw new InvalidOperationException("BFF browser counter has no closed unavailable-page witness.");
        return new(version, restores, witness);
    }

    internal async Task<BffWireResponse> RequestAsync(string host, string path, string cookie = "",
        string method = "GET", string body = "")
    {
        await WriteAsync(new { protocol = 1, action = "request", host, path, cookie, method, body });
        var reply = await ReadAsync("response");
        try
        {
            var status = reply.GetProperty("status").GetInt32();
            var cookies = reply.GetProperty("cookies").EnumerateArray().Select(value => value.GetString()!).ToArray();
            var location = reply.GetProperty("location").GetString();
            var cache = reply.GetProperty("cache").GetString();
            if (status is < 100 or > 599 || cookies.Length > 32 || cookies.Sum(value => value.Length) > 32768
                || (location?.Length ?? 0) > 32768) throw new InvalidOperationException();
            return new(status, cookies, location, cache, reply.GetProperty("data").Clone(),
                reply.GetProperty("rendered").GetBoolean(), reply.GetProperty("privateFree").GetBoolean(),
                reply.TryGetProperty("pageReady", out var pageReady) ? pageReady.GetBoolean() : null);
        }
        catch { throw new InvalidOperationException("BFF native fixture response has an invalid closed shape."); }
    }

    internal async Task CompleteAsync()
    {
        await WriteAsync(new { protocol = 1, action = "finish" });
        await ReadAsync("complete");
        _child.StandardInput.Close();
        await _child.WaitForExitAsync(_deadline.Token);
        await AssertOutputEndedAsync();
        if (_child.ExitCode != 0 || await _errors is not null)
            throw new InvalidOperationException("BFF native fixture failed after owned cleanup.");
        _complete = true;
    }

    internal async Task<BffEntryBrowserReceipt> EntryBrowserAsync(string host, string cookie, string subjectKey)
    {
        await WriteAsync(new { protocol = 1, action = "entry-browser", host, cookie, subjectKey });
        var reply = await ReadAsync("entry_browser");
        try
        {
            if (string.Join(',', reply.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal))
                != "browserPrivateFree,firstItems,historyEntries,historyPrivateFree,htmlPrivateFree,networkPrivateFree,phase,protocol,restoredItems,secondItems")
                throw new InvalidOperationException();
            var result = new BffEntryBrowserReceipt(reply.GetProperty("firstItems").GetInt32(), reply.GetProperty("secondItems").GetInt32(),
                reply.GetProperty("restoredItems").GetInt32(), reply.GetProperty("historyEntries").GetInt32(),
                reply.GetProperty("htmlPrivateFree").GetBoolean(), reply.GetProperty("browserPrivateFree").GetBoolean(),
                reply.GetProperty("historyPrivateFree").GetBoolean(), reply.GetProperty("networkPrivateFree").GetBoolean());
            if (result.FirstItems is < 0 or > 20 || result.SecondItems is < 0 or > 20
                || result.RestoredItems is < 0 or > 20 || result.HistoryEntries is < 2 or > 8)
                throw new InvalidOperationException();
            return result;
        }
        catch { throw new InvalidOperationException("BFF entry browser receipt has an invalid closed shape."); }
    }

    internal async Task DownloadBrowserAsync(string host, string cookie, string subjectKey, byte[] sha256)
    {
        await WriteAsync(new
        {
            protocol = 1,
            action = "download-browser",
            host,
            cookie,
            subjectKey,
            sha256 = Convert.ToHexStringLower(sha256)
        });
        var reply = await ReadAsync("download_browser");
        try
        {
            if (string.Join(',', reply.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal))
                != "digestMatched,interrupted,length,phase,protocol"
                || !reply.GetProperty("interrupted").GetBoolean()
                || !reply.GetProperty("digestMatched").GetBoolean()
                || reply.GetProperty("length").GetInt32() != 64 * 1024 * 1024)
                throw new InvalidOperationException();
        }
        catch { throw new InvalidOperationException("The retained download browser proof was incomplete."); }
    }

    internal async Task InvitationBrowserAsync(string host, string code)
    {
        await WriteAsync(new { protocol = 1, action = "invitation-browser", host, cookie = "", code });
        var reply = await ReadAsync("invitation_browser");
        try
        {
            if (string.Join(',', reply.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal))
                != "browserPrivateFree,captures,exactOrigin,historyPrivateFree,networkPrivateFree,noScript,phase,protocol,script"
                || reply.GetProperty("captures").GetInt32() != 2
                || InvitationBrowserWitnesses.Any(key => !reply.GetProperty(key).GetBoolean()))
                throw new InvalidOperationException();
        }
        catch { throw new InvalidOperationException("BFF invitation browser receipt lacks its closed positive witnesses."); }
    }

    private async Task WriteAsync(object value)
    {
        try
        {
            await _child.StandardInput.WriteLineAsync(JsonSerializer.Serialize(value, Json).AsMemory(), _deadline.Token);
            await _child.StandardInput.FlushAsync(_deadline.Token);
        }
        catch { throw new InvalidOperationException("BFF native fixture private input failed."); }
    }

    private async Task<JsonElement> ReadAsync(string phase)
    {
        var lastStage = "input";
        using var responseBudget = CancellationTokenSource.CreateLinkedTokenSource(_deadline.Token);
        // A browser start may be replaced twice after a 20-second DevTools wait each; 150 seconds leave the
        // observation itself room after the worst accepted start. The fixture's own 4-minute deadline still bounds it.
        responseBudget.CancelAfter(TimeSpan.FromSeconds(phase is "ready" or "held-build" ? 90
            : phase is "entry_browser" or "invitation_browser" or "download_browser" or "browser_result" ? 150 : 40));
        try
        {
            for (var count = 0; count < 8; ++count)
            {
                var line = await ReadBoundedLineAsync(responseBudget.Token);
                if (line is null)
                {
                    await _child.WaitForExitAsync(responseBudget.Token);
                    throw new InvalidOperationException();
                }
                using var parsed = JsonDocument.Parse(line);
                if (parsed.RootElement.GetProperty("protocol").GetInt32() != 1) throw new InvalidOperationException();
                var actual = parsed.RootElement.GetProperty("phase").GetString();
                if (phase is "ready" or "held-build" && actual == "progress")
                {
                    var value = parsed.RootElement.GetProperty("stage").GetString();
                    if (value is not ("compile" or "build" or "start")) throw new InvalidOperationException();
                    lastStage = value;
                    continue;
                }
                if (phase == "browser_result" && actual == "browser_shutdown")
                {
                    if (_shutdownDiagnostic is not null) throw new InvalidOperationException();
                    _shutdownDiagnostic = ParseShutdownDiagnostic(parsed.RootElement);
                    continue;
                }
                if (phase == "browser_result" && actual == "browser_observation")
                {
                    if (_browserObservation is not null) { _browserObservation = null; throw new InvalidOperationException(); }
                    _browserObservation = ParseBrowserObservation(parsed.RootElement, _browserCounter);
                    continue;
                }
                if (actual != phase || _shutdownDiagnostic is not null || _browserObservation is not null) throw new InvalidOperationException();
                return parsed.RootElement.Clone();
            }
            throw new InvalidOperationException();
        }
        catch
        {
            var reason = "response";
            if (responseBudget.IsCancellationRequested) reason = "deadline_" + lastStage;
            else if (_child.HasExited) try { reason = await _errors ?? "exit"; } catch { reason = "output"; }
            var failure = new InvalidOperationException("BFF native fixture did not reach the closed " + phase + "/" + reason + " phase.");
            if (_shutdownDiagnostic is not null) failure.Data["BffBrowserShutdown"] = _shutdownDiagnostic;
            if (_browserObservation is not null && CoherentBrowserObservation(_browserObservation, _shutdownDiagnostic, reason))
                failure.Data["BffBrowserObservation"] = _browserObservation;
            _failure ??= failure;
            throw failure;
        }
    }

    private const string ShutdownStatePattern = @"\A(valid|invalid|absent),[01],[01],[pfr],[pfr],[pfr],[pfr],(live|zero|nonzero|signal),[01],(open|ended|closed|absent),(open|ended|closed|absent)\z";
    private const string BrowserObservationPattern = @"\A(absent|invalid|valid,(entered|listener|next|sessions|requests|watchdog),(0|[1-9][0-9]?|1[0-9]{2}|2[0-4][0-9]|25[0-6]),(0|[1-9][0-9]?|1[0-9]{2}|2[0-4][0-9]|25[0-6]),(0|[1-9][0-9]?|1[0-9]{2}|2[0-4][0-9]|25[0-6]),(0|[1-9][0-9]?|1[0-9]{2}|2[0-4][0-9]|25[0-6]),(0|[1-9][0-9]?|1[0-9]{2}|2[0-4][0-9]|25[0-6]));(not_run|true|false|error);(none|natural_back|persisted_dispatch|persisted_wait|persisted_count)\z";

    internal static string ParseBrowserObservation(JsonElement value, bool counter)
    {
        if (value.ValueKind != JsonValueKind.Object ||
            string.Join(',', value.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal))
                != "operation,phase,probe,protocol,sample" || value.GetProperty("protocol").GetInt32() != 1 ||
            value.GetProperty("phase").GetString() != "browser_observation") throw new InvalidOperationException();
        var sample = value.GetProperty("sample").GetString();
        var probe = value.GetProperty("probe").GetString();
        var operation = value.GetProperty("operation").GetString();
        var result = sample + ";" + probe + ";" + operation;
        if (sample is null || probe is null || operation is null || result.Length > 128 ||
            !System.Text.RegularExpressions.Regex.IsMatch(result, BrowserObservationPattern) ||
            (probe == "not_run") != (operation == "none") || (!counter && probe != "not_run"))
            throw new InvalidOperationException();
        return result;
    }

    internal static string? BrowserObservation(Exception error) => error.Data["BffBrowserObservation"] as string;

    internal static bool CoherentBrowserObservation(string observation, string? shutdown, string reason)
    {
        var parts = observation.Split(';');
        if (parts.Length != 3 || !System.Text.RegularExpressions.Regex.IsMatch(observation, BrowserObservationPattern)) return false;
        var sample = parts[0].Split(',');
        if (sample[0] != "absent" && shutdown is null) return false;
        if (sample[0] == "valid")
        {
            var state = shutdown!.Split(',');
            if (state.Length != 11 || state[0] != "valid" || state[1] != "1") return false;
            var index = sample[1] switch { "listener" => 3, "next" => 4, "sessions" => 5, "requests" => 6, _ => -1 };
            if (index >= 0 && state[index] == "p" || sample[1] == "watchdog" && state[2] != "1") return false;
        }
        if (parts[1] != "not_run")
        {
            var stage = parts[2] == "natural_back" ? "browser-back-revalidation" : "browser-history-revalidation";
            if (reason != stage && !reason.StartsWith(stage + "_cleanup_", StringComparison.Ordinal)) return false;
        }
        return true;
    }

    internal static string ParseShutdownDiagnostic(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object ||
            string.Join(',', value.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal))
                != "phase,protocol,state" || value.GetProperty("protocol").GetInt32() != 1 ||
            value.GetProperty("phase").GetString() != "browser_shutdown") throw new InvalidOperationException();
        var state = value.GetProperty("state").GetString();
        if (state is null || state.Length > 96 || !System.Text.RegularExpressions.Regex.IsMatch(state, ShutdownStatePattern))
            throw new InvalidOperationException();
        return state;
    }

    internal static string? ShutdownDiagnostic(Exception error)
    {
        var state = error.Data["BffBrowserShutdown"] as string;
        return state is not null && state.Length <= 96 && System.Text.RegularExpressions.Regex.IsMatch(state, ShutdownStatePattern)
            ? state : null;
    }

    private async Task AssertOutputEndedAsync()
    {
        if (await ReadBoundedLineAsync(_deadline.Token) is not null)
            throw new InvalidOperationException("BFF native fixture emitted an unexpected extra receipt.");
    }

    private async Task<string?> ReadBoundedLineAsync(CancellationToken token)
    {
        var line = new System.Text.StringBuilder();
        var character = new char[1];
        while (await _child.StandardOutput.ReadAsync(character.AsMemory(), token) == 1)
        {
            if (character[0] == '\n') return line.ToString();
            if (line.Length == 65536) throw new InvalidOperationException("BFF native fixture receipt exceeds its bound.");
            line.Append(character[0]);
        }
        if (line.Length != 0) throw new InvalidOperationException("BFF native fixture receipt is truncated.");
        return null;
    }

    internal static async Task<string?> ReadErrorsAsync(StreamReader reader, CancellationToken token)
    {
        var text = new System.Text.StringBuilder();
        var overflow = false;
        var buffer = new char[1024];
        int read;
        while ((read = await reader.ReadAsync(buffer.AsMemory(), token)) > 0)
            if (text.Length + read <= 256) text.Append(buffer, 0, read); else overflow = true;
        if (text.Length == 0 && !overflow) return null;
        foreach (var stage in ErrorStages)
            foreach (var prefix in new[] { "BFF session fixture failed: ", "BFF browser fixture failed: " })
            {
                var closed = prefix + stage + "\n";
                if (!overflow && text.ToString() == closed) return stage;
                var cleanup = prefix == "BFF browser fixture failed: "
                    ? "BFF browser cleanup failed.\n" : "BFF session cleanup failed.\n";
                if (!overflow && text.ToString() == closed + cleanup) return stage + "_cleanup_failed";
                if (!overflow && prefix == "BFF browser fixture failed: ")
                    foreach (var cleanupStage in ErrorStages.Where(value => value.StartsWith("cleanup-", StringComparison.Ordinal)))
                        if (text.ToString() == closed + "BFF browser cleanup failed: " + cleanupStage + ".\n")
                            return stage + "_cleanup_" + cleanupStage;
                if (text.ToString().Contains(closed, StringComparison.Ordinal)) return stage + "_unexpected_output";
            }
        foreach (var (pattern, reason) in new[] { ("ERR_MODULE_NOT_FOUND", "node_module_missing"),
                     ("SyntaxError", "node_syntax"), ("AbortError", "node_abort"), ("Permission denied", "node_permission") })
            if (text.ToString().Contains(pattern, StringComparison.Ordinal)) return reason;
        return "unexpected_output";
    }

    /// <summary>
    /// <c>await using</c> replaces the exception already in flight with whatever disposal throws. Once this driver
    /// has raised a failure, that failure stays authoritative and a cleanup error only marks it; a cleanup error
    /// with no earlier failure still propagates. <see cref="StartAsync"/> and <see cref="BrowserAsync"/> use the strict
    /// form because they route cleanup errors to their own observers.
    /// </summary>
    public ValueTask DisposeAsync() => new(DisposeKeepingFirstFailureAsync());

    private async Task DisposeKeepingFirstFailureAsync()
    {
        try { await DisposeStrictAsync(); }
        catch (Exception cleanup) when (_failure is not null && Catchable(cleanup))
        {
            _failure.Data["BffCleanupFailed"] = true;
        }
    }

    private Task DisposeStrictAsync() => _disposal ??= DisposeCoreAsync();

    private async Task DisposeCoreAsync()
    {
        using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var forced = false;
        try
        {
            // EOF is a private lifetime signal, not a request to kill Node before
            // it can join its own groups and remove the nested TLS/build tree.
            try { _child.StandardInput.Close(); }
            catch (ObjectDisposedException) { }
            catch (IOException) { }
            var drained = DrainOutputAsync(_child.StandardOutput, budget.Token);
            if (!_child.HasExited)
            {
                using var grace = CancellationTokenSource.CreateLinkedTokenSource(budget.Token);
                grace.CancelAfter(TimeSpan.FromSeconds(15));
                try { await _child.WaitForExitAsync(grace.Token); }
                catch (OperationCanceledException)
                {
                    forced = true;
                    try { _child.Kill(entireProcessTree: true); }
                    catch (InvalidOperationException) when (_child.HasExited) { }
                }
            }
            await _child.WaitForExitAsync(budget.Token);
            await Task.WhenAll(drained, _errors.WaitAsync(budget.Token));
            if (forced) throw new InvalidOperationException("BFF native fixture required forced cleanup.");
            if (_complete && _child.ExitCode != _expectedExit)
                throw new InvalidOperationException("BFF native fixture completed without a successful exit.");
            if (!RemoveEmptyTemporaryRoot())
                throw new InvalidOperationException("BFF native fixture retained its private TLS/build tree.");
        }
        catch (OperationCanceledException) { throw new InvalidOperationException("BFF native fixture cleanup could not be confirmed."); }
        finally { _deadline.Dispose(); _child.Dispose(); }
    }

    private bool RemoveEmptyTemporaryRoot()
    {
        try
        {
            if (!Directory.Exists(_temporaryRoot)) return true;
            if (Directory.EnumerateFileSystemEntries(_temporaryRoot).Any()) return false;
            Directory.Delete(_temporaryRoot); // Never recursively hide incomplete child cleanup.
            return true;
        }
        catch { return false; }
    }

    private static async Task DrainOutputAsync(StreamReader reader, CancellationToken token)
    {
        var buffer = new char[1024];
        while (await reader.ReadAsync(buffer.AsMemory(), token) != 0) { }
    }
}

internal sealed record BffWireResponse(int Status, string[] Cookies, string? Location, string? Cache,
    JsonElement Data, bool Rendered, bool PrivateFree, bool? PageReady = null);
internal sealed record BffBrowserReceipt(string Version, int NaturalRestores, string? CounterWitness);
internal sealed record BffEntryBrowserReceipt(int FirstItems, int SecondItems, int RestoredItems, int HistoryEntries,
    bool HtmlPrivateFree, bool BrowserPrivateFree, bool HistoryPrivateFree, bool NetworkPrivateFree);

/// <summary>Separate HTTP-chain jars; browser storage rules are proved by the actual browser case.</summary>
internal sealed class BffWireCookies
{
    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);
    internal string Header => string.Join("; ", _values.Select(value => value.Key + "=" + value.Value));
    internal void Apply(BffWireResponse response)
    {
        foreach (var cookie in response.Cookies)
        {
            var pair = cookie.Split(';', 2)[0];
            var equal = pair.IndexOf('=');
            if (equal < 1) throw new InvalidOperationException("BFF native fixture cookie is malformed.");
            var name = pair[..equal];
            var value = pair[(equal + 1)..];
            if (value.Length == 0) _values.Remove(name);
            else _values[name] = value;
        }
    }
}
