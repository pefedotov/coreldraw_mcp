using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CorelMcp.Config;
using CorelMcp.Corel;
using CorelMcp.Mcp;
using CorelMcp.Updates;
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

        /// <summary>The release offered in the update panel, or null when there is none.</summary>
        private UpdateInfo _update;
        private bool _checkingUpdates;
        private bool _downloadingUpdate;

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
            Loaded += async (s, e) =>
            {
                ReplayLog();
                RefreshStatus();
                if ((AddonConfig.Current ?? AddonConfig.Load()).CheckForUpdates)
                    await CheckForUpdatesAsync(false);
            };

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

        private const string ReleasesUrl =
            "https://github.com/pefedotov/coreldraw_mcp/releases";

        /// <summary>Manual "Check updates" button: report the result even when nothing is newer.</summary>
        private async void OnCheckUpdates(object sender, RoutedEventArgs e)
        {
            await CheckForUpdatesAsync(true);
        }

        /// <summary>
        /// Ask GitHub for the latest release. Automatic checks stay silent unless an update is
        /// found; a manual check also reports "up to date" and network errors.
        /// </summary>
        private async Task CheckForUpdatesAsync(bool manual)
        {
            if (_checkingUpdates || _downloadingUpdate) return;

            _checkingUpdates = true;
            CheckUpdatesButton.IsEnabled = false;
            if (manual) UpdateStatus.Text = "Checking GitHub for a newer release...";

            try
            {
                var current = McpProtocol.ServerVersion;
                var major = UpdateChecker.CorelMajorFromAddonPath(AddonConfig.AddonDirectory);
                if (major <= 0)
                    throw new InvalidOperationException(
                        "Cannot determine the CorelDRAW release from the add-on folder.");

                var culture = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
                var update = await UpdateChecker.CheckAsync(current, major, culture, CancellationToken.None);

                if (update == null)
                {
                    _update = null;
                    UpdatePanel.Visibility = Visibility.Collapsed;
                    if (manual)
                        MessageBox.Show("You have the latest version (" + current + ").",
                            "CorelDRAW MCP", MessageBoxButton.OK, MessageBoxImage.Information);
                    return;
                }

                _update = update;
                UpdateText.Text = "Version " + update.Tag.TrimStart('v', 'V') +
                                  " is available; you have " + current + ".";
                UpdateStatus.Text =
                    "The package is downloaded first, then installed only after you confirm. " +
                    "Saving your work is recommended: the installer closes CorelDRAW.";
                UpdatePanel.Visibility = Visibility.Visible;
                Log.Info("Update available: " + update.Tag + " (" + update.AssetName + ").");
            }
            catch (Exception ex)
            {
                if (manual) ReportFailure("Could not check for updates", ex);
                else Log.Warn("Update check failed: " + ex.Message);
            }
            finally
            {
                _checkingUpdates = false;
                CheckUpdatesButton.IsEnabled = true;
            }
        }

        /// <summary>
        /// Download the package after an explicit confirmation, verify it and start the MSI.
        /// The MSI asks for elevation itself and closes CorelDRAW before replacing the add-on.
        /// </summary>
        private async void OnInstallUpdate(object sender, RoutedEventArgs e)
        {
            if (_update == null || _downloadingUpdate) return;

            var answer = MessageBox.Show(
                "Download and install CorelDRAW MCP " + _update.Tag.TrimStart('v', 'V') + "?\r\n\r\n" +
                "Save your work first. The installer closes CorelDRAW to replace the running add-on; " +
                "start CorelDRAW again when it finishes.",
                "CorelDRAW MCP update", MessageBoxButton.OKCancel, MessageBoxImage.Warning);
            if (answer != MessageBoxResult.OK) return;

            _downloadingUpdate = true;
            SetUpdateButtons(false);
            UpdateProgress.Visibility = Visibility.Visible;
            UpdateProgress.Value = 0;
            UpdateStatus.Text = "Downloading " + _update.AssetName + "...";

            string path = null;
            try
            {
                path = Path.Combine(UpdateDirectory(), Path.GetFileName(_update.AssetName));
                var progress = new Progress<double>(value => UpdateProgress.Value = value * 100.0);
                await UpdateChecker.DownloadAsync(_update.DownloadUrl, path, progress, CancellationToken.None);

                UpdateStatus.Text = "Verifying the download...";
                if (_update.AssetSize > 0 && new FileInfo(path).Length != _update.AssetSize)
                    throw new InvalidOperationException("The downloaded package has an unexpected size.");

                if (!string.IsNullOrEmpty(_update.Sha256))
                {
                    var actual = UpdateChecker.ComputeSha256(path);
                    if (!string.Equals(actual, _update.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException(
                            "The downloaded package failed its SHA-256 check.");
                    Log.Info("Update package SHA-256 verified.");
                }
                else
                {
                    Log.Warn("The release does not publish a SHA-256 for " + _update.AssetName +
                             "; relying on HTTPS and the installer's UAC prompt.");
                }

                UpdateStatus.Text = "Starting the installer. CorelDRAW will close; start it again afterwards.";
                var start = new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "msiexec.exe",
                    Arguments = "/i \"" + path + "\"",
                    UseShellExecute = true,
                    Verb = "runas"
                };
                System.Diagnostics.Process.Start(start);
                Log.Info("Update installer started: " + path);
            }
            catch (Exception ex)
            {
                if (path != null)
                {
                    try { File.Delete(path); } catch { }
                }
                UpdateStatus.Text = "The update was not installed.";
                ReportFailure("Could not download or start the update", ex);
            }
            finally
            {
                _downloadingUpdate = false;
                SetUpdateButtons(true);
            }
        }

        private void OnReleaseNotes(object sender, RoutedEventArgs e)
        {
            try
            {
                var url = _update != null && _update.ReleaseUrl != null &&
                          _update.ReleaseUrl.StartsWith("https://github.com/pefedotov/coreldraw_mcp/releases/",
                              StringComparison.OrdinalIgnoreCase)
                    ? _update.ReleaseUrl
                    : ReleasesUrl;
                var start = new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true };
                System.Diagnostics.Process.Start(start);
            }
            catch (Exception ex)
            {
                ReportFailure("Could not open the release notes", ex);
            }
        }

        private void OnDismissUpdate(object sender, RoutedEventArgs e)
        {
            _update = null;
            UpdatePanel.Visibility = Visibility.Collapsed;
        }

        private void SetUpdateButtons(bool enabled)
        {
            InstallUpdateButton.IsEnabled = enabled;
            ReleaseNotesButton.IsEnabled = enabled;
            DismissUpdateButton.IsEnabled = enabled;
        }

        /// <summary>Where downloaded packages wait for the installer.</summary>
        private static string UpdateDirectory()
        {
            var directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CorelMcp", "update");
            Directory.CreateDirectory(directory);

            // An installer is started immediately after the download; keep a week of failed
            // attempts around for inspection, not every package ever downloaded.
            try
            {
                var cutoff = DateTime.UtcNow.AddDays(-7);
                foreach (var file in Directory.GetFiles(directory, "*.msi"))
                {
                    if (File.GetLastWriteTimeUtc(file) < cutoff) File.Delete(file);
                }
            }
            catch { }

            return directory;
        }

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
