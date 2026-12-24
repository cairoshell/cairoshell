using CairoDesktop.Application.Interfaces;
using CairoDesktop.Application.Structs;
using CairoDesktop.Common;
using CairoDesktop.Common.Localization;
using CairoDesktop.ExtensionManager.Packaging;
using CairoDesktop.ExtensionManager.Services;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace CairoDesktop.ExtensionManager.Commands
{
    public class OpenExtensionManagerCommand : ICairoCommand, IDisposable
    {
        public ICairoCommandInfo Info => _info;

        private readonly ICairoApplication _cairoApplication;
        private readonly ICommandService _commandService;
        private readonly ExtensionInstaller _installer;
        private readonly ILogger<ExtensionManagerWindow> _logger;
        private readonly Settings _settings;
        private readonly ExtensionUpdateService _updateService;
        private readonly OpenExtensionManagerCommandInfo _info = new OpenExtensionManagerCommandInfo();

        private ExtensionManagerWindow _window;

        public OpenExtensionManagerCommand(ICairoApplication cairoApplication, ICommandService commandService, ExtensionInstaller installer,
            ExtensionUpdateService updateService, ILogger<ExtensionManagerWindow> logger, Settings settings)
        {
            _cairoApplication = cairoApplication;
            _commandService = commandService;
            _installer = installer;
            _logger = logger;
            _settings = settings;
            _updateService = updateService;

            _updateService.UpdatesChanged += UpdateService_UpdatesChanged;
        }

        public bool Execute(params (string name, object value)[] parameters)
        {
            if (_window == null)
            {
                _window = new ExtensionManagerWindow(_cairoApplication, _commandService, _installer, _updateService, _logger, _settings);
                _window.Closed += (sender, e) => _window = null;
            }

            _window.Show();
            _window.Activate();

            return true;
        }

        private void UpdateService_UpdatesChanged(object sender, EventArgs e)
        {
            _info.HasUpdates = _updateService.Updates.Count > 0;
        }

        public void Dispose()
        {
            _updateService.UpdatesChanged -= UpdateService_UpdatesChanged;
        }
    }

    public class OpenExtensionManagerCommandInfo : ICairoCommandInfo, INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        public string Identifier => "OpenExtensionManager";

        public string Description => "Opens the Extension Manager.";

        public string Label => HasUpdates ? DisplayString.sExtensionManager_UpdatesAvailable : DisplayString.sExtensionManager;

        public bool IsAvailable => true;

        public IReadOnlyCollection<CairoCommandParameter> Parameters => null;

        private bool _hasUpdates;
        internal bool HasUpdates
        {
            get => _hasUpdates;
            set
            {
                if (_hasUpdates != value)
                {
                    _hasUpdates = value;
                    PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Label)));
                }
            }
        }
    }
}
