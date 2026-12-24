using CairoDesktop.Application.Interfaces;
using CairoDesktop.Common;
using CairoDesktop.ExtensionManager.Packaging;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CairoDesktop.ExtensionManager.Services
{
    /// <summary>
    /// Periodically checks whether installed extensions have updates. Updates are only installed when the user asks.
    /// </summary>
    public class ExtensionUpdateService : BackgroundService
    {
        private static readonly TimeSpan InitialDelay = TimeSpan.FromMinutes(2);
        private static readonly TimeSpan Interval = TimeSpan.FromHours(12);

        private readonly ICairoApplication _cairoApplication;
        private readonly ExtensionInstaller _installer;
        private readonly ILogger<ExtensionUpdateService> _logger;
        private readonly Settings _settings;

        /// <summary>
        /// Updates found by the last check that have not been installed. Only access from the UI thread.
        /// </summary>
        public IReadOnlyList<ExtensionPackage> Updates { get; private set; } = new List<ExtensionPackage>();

        /// <summary>
        /// Raised on the UI thread when <see cref="Updates"/> changes
        /// </summary>
        public event EventHandler UpdatesChanged;

        public ExtensionUpdateService(ICairoApplication cairoApplication, ExtensionInstaller installer, ILogger<ExtensionUpdateService> logger, Settings settings)
        {
            _cairoApplication = cairoApplication;
            _installer = installer;
            _logger = logger;
            _settings = settings;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            TimeSpan delay = InitialDelay;

            while (true)
            {
                await Task.Delay(delay, stoppingToken).ConfigureAwait(false);
                delay = Interval;

                if (!_settings.CheckForExtensionUpdates)
                {
                    continue;
                }

                try
                {
                    IReadOnlyList<ExtensionPackage> updates = await _installer.FindUpdatesAsync(stoppingToken).ConfigureAwait(false);
                    _cairoApplication.Dispatch(() => SetUpdates(updates));
                }
                catch (Exception e) when (!stoppingToken.IsCancellationRequested)
                {
                    // Most likely offline. An unhandled exception here would stop the host, so try again next time instead.
                    _logger.LogWarning($"Unable to check for extension updates: {e.Message}");
                }
            }
        }

        /// <summary>
        /// Checks for updates immediately. Must be called from the UI thread.
        /// </summary>
        public async Task CheckForUpdatesAsync()
        {
            SetUpdates(await _installer.FindUpdatesAsync());
        }

        /// <summary>
        /// Forgets about an update because the extension was changed. Must be called from the UI thread.
        /// </summary>
        public void ClearUpdate(string extensionName)
        {
            SetUpdates(Updates.Where(u => !string.Equals(u.Name, extensionName, StringComparison.OrdinalIgnoreCase)).ToList());
        }

        private void SetUpdates(IReadOnlyList<ExtensionPackage> updates)
        {
            Updates = updates;
            UpdatesChanged?.Invoke(this, EventArgs.Empty);
        }
    }
}
