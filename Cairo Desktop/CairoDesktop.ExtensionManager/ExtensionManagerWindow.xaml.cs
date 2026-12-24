using CairoDesktop.Application.Interfaces;
using CairoDesktop.Common;
using CairoDesktop.Common.Localization;
using CairoDesktop.ExtensionManager.Packaging;
using CairoDesktop.ExtensionManager.Services;
using ManagedShell.Interop;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace CairoDesktop.ExtensionManager
{
    public partial class ExtensionManagerWindow : Window
    {
        private static readonly DependencyPropertyKey IsIdlePropertyKey = DependencyProperty.RegisterReadOnly(
            nameof(IsIdle), typeof(bool), typeof(ExtensionManagerWindow), new PropertyMetadata(true));

        public static readonly DependencyProperty IsIdleProperty = IsIdlePropertyKey.DependencyProperty;

        private readonly ICairoApplication _cairoApplication;
        private readonly ICommandService _commandService;
        private readonly ExtensionInstaller _installer;
        private readonly ILogger<ExtensionManagerWindow> _logger;
        private readonly ExtensionUpdateService _updateService;

        private IInputElement _focusedElement;

        /// <summary>
        /// False while an operation is in progress
        /// </summary>
        public bool IsIdle
        {
            get => (bool)GetValue(IsIdleProperty);
            private set
            {
                // Disabling the focused button clears its focus, so restore it once the button is enabled again
                if (!value && _focusedElement == null)
                {
                    _focusedElement = FocusManager.GetFocusedElement(this);
                }

                SetValue(IsIdlePropertyKey, value);
                RestoreFocus();
            }
        }

        public ExtensionManagerWindow(ICairoApplication cairoApplication, ICommandService commandService, ExtensionInstaller installer,
            ExtensionUpdateService updateService, ILogger<ExtensionManagerWindow> logger, Settings settings)
        {
            _cairoApplication = cairoApplication;
            _commandService = commandService;
            _installer = installer;
            _logger = logger;
            _updateService = updateService;

            InitializeComponent();

            CheckAutomaticallyCheckBox.DataContext = settings;
            _updateService.UpdatesChanged += UpdateService_UpdatesChanged;

            RefreshExtensions();
        }

        #region Actions
        private async Task FindAndInstall(string source)
        {
            IReadOnlyList<ExtensionPackage> packages = null;

            await Run(DisplayString.sExtensionManager_StatusSearching, async () =>
            {
                packages = await _installer.FindPackagesAsync(source);
                StatusText.Text = "";
            });

            // The window may have been closed while searching
            if (packages != null && IsVisible)
            {
                ConfirmInstall(packages);
            }
        }

        private void ConfirmInstall(IReadOnlyList<ExtensionPackage> packages)
        {
            string message = string.Format(DisplayString.sExtensionManager_InstallWarning, packages[0].Repository?.ToString() ?? packages[0].FilePath);

            if (packages.Count == 1)
            {
                TrackDialog(CairoMessage.ShowOkCancel(message,
                    string.Format(DisplayString.sExtensionManager_InstallTitle, packages[0].Name),
                    CairoMessageImage.Warning, DisplayString.sExtensionManager_Install, null,
                    async result =>
                    {
                        if (result == true)
                        {
                            await Install(packages);
                        }
                    }));
                return;
            }

            var picker = new ExtensionPicker(packages);
            CairoMessage.ShowControl(message,
                DisplayString.sExtensionManager_InstallMultipleTitle,
                CairoMessageImage.Warning, picker, DisplayString.sExtensionManager_Install, null,
                async result =>
                {
                    if (result != true)
                    {
                        return;
                    }

                    if (picker.SelectedPackages.Count == 0)
                    {
                        StatusText.Text = DisplayString.sExtensionManager_StatusNoneSelected;
                        return;
                    }

                    await Install(picker.SelectedPackages);
                });
            TrackDialog(GetWindow(picker));
        }

        /// <summary>
        /// Makes a dialog belong to this window, and prevents operations from being started until it closes
        /// </summary>
        private void TrackDialog(Window dialog)
        {
            IsIdle = false;
            dialog.Owner = this;
            dialog.Closed += (sender, e) => IsIdle = true;
        }

        private Task Install(IReadOnlyList<ExtensionPackage> packages)
        {
            string names = string.Join(", ", packages.Select(p => p.Name));

            return Run(string.Format(DisplayString.sExtensionManager_StatusInstalling, names), async () =>
            {
                foreach (ExtensionPackage package in packages)
                {
                    await _installer.InstallAsync(package);
                    _updateService.ClearUpdate(package.Name);
                }

                SourceInput.Clear();
                StatusText.Text = string.Format(DisplayString.sExtensionManager_StatusInstalled, names);
            });
        }

        private void ConfirmRemove(ExtensionInfo extension)
        {
            TrackDialog(CairoMessage.ShowOkCancel(DisplayString.sExtensionManager_RemoveMessage,
                string.Format(DisplayString.sExtensionManager_RemoveTitle, extension.Name),
                CairoMessageImage.Information, DisplayString.sExtensionManager_Remove, null,
                async result =>
                {
                    if (result == true)
                    {
                        await Remove(extension);
                    }
                }));
        }

        private Task Remove(ExtensionInfo extension)
        {
            return Run("", () =>
            {
                _installer.Remove(extension);
                _updateService.ClearUpdate(extension.Name);

                StatusText.Text = string.Format(DisplayString.sExtensionManager_StatusRemoved, extension.Name);
                return Task.CompletedTask;
            });
        }

        private void RestoreFocus()
        {
            // Taking focus from another of Cairo's windows would close its open menus, so wait until this one is activated
            bool isFocusElsewhere = Keyboard.FocusedElement is DependencyObject element && GetWindow(element) is Window window && window != this;

            if (IsIdle && IsActive && !isFocusElsewhere)
            {
                _focusedElement?.Focus();
                _focusedElement = null;
            }
        }

        /// <summary>
        /// Runs an operation, preventing others from being started until it finishes, and displays any error
        /// </summary>
        private async Task Run(string status, Func<Task> operation)
        {
            if (!IsIdle)
            {
                return;
            }

            IsIdle = false;
            StatusText.Text = status;

            try
            {
                await operation();
            }
            catch (ExtensionException e)
            {
                _logger.LogInformation($"Extension Manager: {e.Message}");
                StatusText.Text = GetErrorMessage(e);
            }
            catch (Exception e)
            {
                _logger.LogError($"Extension Manager: {e}");
                StatusText.Text = GetErrorMessage(e);
            }
            finally
            {
                IsIdle = true;
                RefreshExtensions();
            }
        }

        private static string GetErrorMessage(Exception exception)
        {
            if (!(exception is ExtensionException extensionException))
            {
                return string.Format(DisplayString.sExtensionManager_ErrorUnknown, exception.Message);
            }

            string message;

            switch (extensionException.Error)
            {
                case ExtensionError.InvalidSource:
                    message = DisplayString.sExtensionManager_ErrorInvalidSource;
                    break;
                case ExtensionError.RepositoryNotFound:
                    message = DisplayString.sExtensionManager_ErrorRepositoryNotFound;
                    break;
                case ExtensionError.NoRelease:
                    message = DisplayString.sExtensionManager_ErrorNoRelease;
                    break;
                case ExtensionError.NoCompatibleBuild:
                    message = DisplayString.sExtensionManager_ErrorNoCompatibleBuild;
                    break;
                case ExtensionError.NoExtensionInPackage:
                    message = DisplayString.sExtensionManager_ErrorNoExtensionInPackage;
                    break;
                case ExtensionError.IncludedWithCairo:
                    message = DisplayString.sExtensionManager_ErrorIncludedWithCairo;
                    break;
                case ExtensionError.FileConflict:
                    message = DisplayString.sExtensionManager_ErrorFileConflict;
                    break;
                case ExtensionError.RateLimited:
                    message = DisplayString.sExtensionManager_ErrorRateLimited;
                    break;
                case ExtensionError.NetworkFailure:
                    message = DisplayString.sExtensionManager_ErrorNetworkFailure;
                    break;
                case ExtensionError.CorruptDownload:
                    message = DisplayString.sExtensionManager_ErrorCorruptDownload;
                    break;
                default:
                    message = DisplayString.sExtensionManager_ErrorUnknown;
                    break;
            }

            return string.Format(message, extensionException.Subject, RuntimeTarget.Current);
        }

        private void RefreshExtensions()
        {
            try
            {
                ExtensionList.ItemsSource = _installer.GetExtensions()
                    .Select(e => new ExtensionViewModel(e, _updateService.Updates.FirstOrDefault(u => string.Equals(u.Name, e.Name, StringComparison.OrdinalIgnoreCase))))
                    .ToList();
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                _logger.LogError($"Extension Manager: Unable to list extensions: {e}");
                StatusText.Text = GetErrorMessage(e);
            }

            NoExtensionsText.Visibility = ExtensionList.HasItems ? Visibility.Collapsed : Visibility.Visible;
            RestartButton.Visibility = _installer.IsRestartPending ? Visibility.Visible : Visibility.Collapsed;
        }
        #endregion

        #region Event handlers
        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            RestoreFocus();
        }

        private void Window_SourceInitialized(object sender, EventArgs e)
        {
            NativeMethods.SetForegroundWindow(new WindowInteropHelper(this).Handle);
            SourceInput.Focus();
        }

        private void Window_Closed(object sender, EventArgs e)
        {
            _updateService.UpdatesChanged -= UpdateService_UpdatesChanged;
        }

        private void UpdateService_UpdatesChanged(object sender, EventArgs e)
        {
            RefreshExtensions();
        }

        private async void InstallButton_Click(object sender, RoutedEventArgs e)
        {
            if (!string.IsNullOrWhiteSpace(SourceInput.Text))
            {
                await FindAndInstall(SourceInput.Text);
            }
        }

        private async void BrowseButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Filter = $"{DisplayString.sExtensionManager_FileType} (*.zip;*.dll)|*.zip;*.dll"
            };

            if (dialog.ShowDialog(this) == true)
            {
                await FindAndInstall(dialog.FileName);
            }
        }

        private async void UpdateButton_Click(object sender, RoutedEventArgs e)
        {
            // The user already chose to trust this repository when installing from it
            await Install(new[] { GetExtension(sender).Update });
        }

        private void RemoveButton_Click(object sender, RoutedEventArgs e)
        {
            ConfirmRemove(GetExtension(sender).Info);
        }

        private async void CheckForUpdatesButton_Click(object sender, RoutedEventArgs e)
        {
            await Run(DisplayString.sExtensionManager_StatusChecking, async () =>
            {
                await _updateService.CheckForUpdatesAsync();

                StatusText.Text = _updateService.Updates.Count > 0
                    ? DisplayString.sExtensionManager_StatusUpdatesFound
                    : DisplayString.sExtensionManager_StatusUpToDate;
            });
        }

        private void OpenFolderButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Directory.CreateDirectory(_installer.ExtensionsFolder);
                _commandService.InvokeCommand("OpenLocationInWindow", ("Path", _installer.ExtensionsFolder));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                StatusText.Text = GetErrorMessage(ex);
            }
        }

        private void RestartButton_Click(object sender, RoutedEventArgs e)
        {
            _cairoApplication.RestartCairo();
        }

        private static ExtensionViewModel GetExtension(object sender)
        {
            return (ExtensionViewModel)((FrameworkElement)sender).DataContext;
        }
        #endregion
    }
}
