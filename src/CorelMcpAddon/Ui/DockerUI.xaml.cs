using System;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CorelMcp.Config;
using CorelMcp.Corel;
using CorelMcp.Mcp;
using corel = Corel.Interop.VGCore;

namespace CorelMcp
{
    /// <summary>
    /// The docker panel hosted in-process by CorelDRAW (declared as a "wpfhost" item in
    /// AppUI.xslt). Shows server status/log and lets the user start/stop the endpoint.
    /// CorelDRAW passes the live Application object to the constructor.
    /// </summary>
    public partial class DockerUI : UserControl
    {
        private readonly corel.Application _corelApp;

        /// <summary>Kept in step with <see cref="Log"/>'s ring buffer; the TextBox shows this text.</summary>
        private const int MaxLogLines = 500;
        private readonly System.Collections.Generic.List<string> _logLines =
            new System.Collections.Generic.List<string>();

        /// <summary>
        /// Lines that arrived while the user had text selected. Changing a TextBox's text drops
        /// the selection, which would make "select the interesting part and copy it" impossible
        /// on a live log, so the new lines wait until the selection is cleared.
        /// </summary>
        private readonly System.Collections.Generic.List<string> _heldLines =
            new System.Collections.Generic.List<string>();

        /// <summary>
        /// Lines that arrived since the last repaint. Every log line must not rebuild a 500-line
        /// TextBox on CorelDRAW's UI thread - that thread also executes the COM calls.
        /// </summary>
        private readonly object _pendingGate = new object();
        private readonly System.Collections.Generic.List<string> _pending =
            new System.Collections.Generic.List<string>();
        private int _flushScheduled;

        public DockerUI(object app)
        {
            InitializeComponent();
            _corelApp = app as corel.Application;

            try
            {
                // Normally already initialised by the add-on entry point; this covers the
                // case where the docker is loaded without it.
                if (!CorelBridge.IsInitialized && _corelApp != null)
                    CorelBridge.Initialize(_corelApp);
            }
            catch (Exception ex)
            {
                Log.Error("DockerUI could not initialise the Corel bridge", ex);
            }

            try
            {
                // Make opening the docker sufficient to get a running endpoint, even if the
                // add-on entry point was never called.
                Log.Info("DockerUI constructor entered.");
                var config = AddonConfig.Load();
                if (config.AutoStart && McpServer.Instance == null)
                    McpServer.Start(config);
            }
            catch (Exception ex)
            {
                Log.Error("DockerUI could not auto-start the MCP server", ex);
            }

            Log.OnLog += OnLogLine;
            Unloaded += (s, e) => Log.OnLog -= OnLogLine;
            Loaded += (s, e) => { ReplayLog(); RefreshStatus(); };

            ReplayLog();
            RefreshStatus();
        }

        private void OnLogLine(string line)
        {
            lock (_pendingGate)
            {
                _pending.Add(line);
                if (_pending.Count > MaxLogLines) _pending.RemoveRange(0, _pending.Count - MaxLogLines);
            }

            // One queued repaint per burst, however many lines arrive. Log events come from HTTP
            // worker threads, so the repaint still has to be marshalled onto the UI thread.
            if (System.Threading.Interlocked.Exchange(ref _flushScheduled, 1) == 0)
            {
                try
                {
                    Dispatcher.BeginInvoke((Action)FlushPending);
                }
                catch
                {
                    // Dispatcher may already be shut down during app exit.
                    System.Threading.Interlocked.Exchange(ref _flushScheduled, 0);
                }
            }
        }

        private void FlushPending()
        {
            System.Threading.Interlocked.Exchange(ref _flushScheduled, 0);

            string[] lines;
            lock (_pendingGate)
            {
                if (_pending.Count == 0) return;
                lines = _pending.ToArray();
                _pending.Clear();
            }

            AppendLines(lines);
        }

        private void ReplayLog()
        {
            lock (_pendingGate) _pending.Clear();
            _logLines.Clear();
            _heldLines.Clear();
            _logLines.AddRange(Log.Snapshot());
            TrimLog();
            RenderLog();
            LogText.ScrollToEnd();
            UpdateLogHint();
        }

        private void AppendLines(System.Collections.Generic.IEnumerable<string> lines)
        {
            var batch = new System.Collections.Generic.List<string>(lines);
            if (batch.Count == 0) return;

            if (LogText.SelectionLength > 0)
            {
                // A selection can stay in place for hours; without a cap the held lines would grow
                // for as long as the panel is open.
                _heldLines.AddRange(batch);
                while (_heldLines.Count > MaxLogLines) _heldLines.RemoveAt(0);
                UpdateLogHint();
                return;
            }

            // Follow the tail only if the user is already there: someone reading an older moment
            // should not be pulled to the bottom by the next request that comes in.
            var followTail = IsLogAtTail();
            var offset = LogText.VerticalOffset;

            _logLines.AddRange(batch);
            TrimLog();
            RenderLog();

            if (followTail) LogText.ScrollToEnd();
            else LogText.ScrollToVerticalOffset(offset);
            UpdateLogHint();
        }

        private void TrimLog()
        {
            while (_logLines.Count > MaxLogLines) _logLines.RemoveAt(0);
        }

        private void RenderLog()
        {
            LogText.Text = string.Join(Environment.NewLine, _logLines);
        }

        private bool IsLogAtTail()
        {
            // TextBoxBase has no ScrollableHeight; it is ExtentHeight - ViewportHeight.
            return LogText.VerticalOffset >= LogText.ExtentHeight - LogText.ViewportHeight - 1;
        }

        /// <summary>The selection is gone, so the lines that were held back can go in.</summary>
        private void FlushHeldLines()
        {
            if (_heldLines.Count == 0) return;

            var followTail = IsLogAtTail();
            _logLines.AddRange(_heldLines);
            _heldLines.Clear();
            TrimLog();
            RenderLog();
            if (followTail) LogText.ScrollToEnd();
        }

        private void OnLogSelectionChanged(object sender, RoutedEventArgs e)
        {
            if (LogText.SelectionLength == 0) FlushHeldLines();
            UpdateLogHint();
        }

        private void UpdateLogHint()
        {
            LogHint.Text = _heldLines.Count > 0
                ? _heldLines.Count + " new line(s) are held back while the selection is active - click in the log to catch up."
                : "Select any part with the mouse and press Ctrl+C, or right-click for more.";
        }

        /// <summary>Copy the whole visible log - the usual thing to attach to a bug report.</summary>
        private void OnCopyLog(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_logLines.Count == 0) return;
                Clipboard.SetText(string.Join(Environment.NewLine, _logLines));
                Log.Info("Log copied to the clipboard (" + _logLines.Count + " line(s)).");
            }
            catch (Exception ex)
            {
                ReportFailure("Could not copy the log", ex);
            }
        }

        private void OnCopySelection(object sender, RoutedEventArgs e)
        {
            try
            {
                if (LogText.SelectionLength == 0) return;
                Clipboard.SetText(LogText.SelectedText);
                Log.Info("Log selection copied to the clipboard.");
            }
            catch (Exception ex)
            {
                ReportFailure("Could not copy the selected log text", ex);
            }
        }

        private void OnSelectAllLog(object sender, RoutedEventArgs e)
        {
            LogText.SelectAll();
        }

        private void RefreshStatus()
        {
            var server = McpServer.Instance;
            if (server != null && server.IsRunning)
            {
                StatusText.Text = "running - " + server.StatusJson()["toolCount"] + " tools";
                StatusText.Foreground = new SolidColorBrush(Color.FromRgb(0x10, 0x7C, 0x10));
                EndpointText.Text = server.Endpoint;
            }
            else
            {
                StatusText.Text = "stopped";
                StatusText.Foreground = new SolidColorBrush(Color.FromRgb(0x8A, 0x8A, 0x8A));
                try { EndpointText.Text = AddonConfig.Load().HttpPrefix + "mcp"; }
                catch { EndpointText.Text = ""; }
            }
        }

        private void OnStart(object sender, RoutedEventArgs e)
        {
            try
            {
                McpServer.Start(AddonConfig.Load());
            }
            catch (Exception ex)
            {
                ReportFailure("Could not start the MCP server", ex);
            }
            RefreshStatus();
        }

        private void OnStop(object sender, RoutedEventArgs e)
        {
            McpServer.Stop();
            RefreshStatus();
        }

        /// <summary>
        /// Open the tool list so the user can enable or disable individual MCP tools.
        /// The choice is written to config.json and applied to the running server at once.
        /// </summary>
        private void OnTools(object sender, RoutedEventArgs e)
        {
            try
            {
                var config = AddonConfig.Load();
                var disabled = new System.Collections.Generic.HashSet<string>(
                    config.DisabledToolNames(), StringComparer.Ordinal);

                var names = new System.Collections.Generic.List<string>();
                foreach (var tool in ToolCatalog.Build().List()) names.Add(tool.Name);

                var window = new ToolsWindow(names, disabled);
                var owner = Window.GetWindow(this);
                if (owner != null) window.Owner = owner;
                if (window.ShowDialog() != true) return;

                var stillDisabled = window.DisabledNames();
                config.DisabledTools = string.Join(",", stillDisabled);
                config.Save();

                var server = McpServer.Instance;
                if (server != null) server.Protocol.SetDisabledTools(stillDisabled);
                Log.Info("MCP tool list updated: " + (names.Count - stillDisabled.Count) +
                         " of " + names.Count + " tool(s) enabled.");
                RefreshStatus();
            }
            catch (Exception ex)
            {
                ReportFailure("Could not change the MCP tool list", ex);
            }
        }

        private void OnCopyConfig(object sender, RoutedEventArgs e)
        {
            try
            {
                var snippet = new StringBuilder();
                snippet.AppendLine("{");
                snippet.AppendLine("  \"mcpServers\": {");
                snippet.AppendLine("    \"coreldraw\": {");
                snippet.AppendLine("      \"type\": \"http\",");
                snippet.AppendLine("      \"url\": \"" + EndpointText.Text + "\"");
                snippet.AppendLine("    }");
                snippet.AppendLine("  }");
                snippet.AppendLine("}");
                Clipboard.SetText(snippet.ToString());
                Log.Info("Client configuration copied to the clipboard.");
            }
            catch (Exception ex)
            {
                ReportFailure("Could not copy the client configuration", ex);
            }
        }

        /// <summary>Open the client-configuration reference in the default browser.</summary>
        private void OnDocs(object sender, RoutedEventArgs e)
        {
            try
            {
                var start = new System.Diagnostics.ProcessStartInfo(DocsUrl);
                start.UseShellExecute = true;
                System.Diagnostics.Process.Start(start);
                Log.Info("Opened the documentation at " + DocsUrl);
            }
            catch (Exception ex)
            {
                ReportFailure("Could not open the documentation (" + DocsUrl + ")", ex);
            }
        }

        private const string DocsUrl =
            "https://github.com/pefedotov/coreldraw_mcp/blob/main/docs/client-config.md";

        /// <summary>
        /// A panel action failed. The Log pane may not even be on screen, so say it where the user
        /// is looking - a MessageBox - and keep the details in the log for the bug report.
        /// </summary>
        private void ReportFailure(string summary, Exception exception)
        {
            Log.Error(summary, exception);
            MessageBox.Show(summary + ":\r\n\r\n" + exception.Message,
                "CorelDRAW MCP", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
