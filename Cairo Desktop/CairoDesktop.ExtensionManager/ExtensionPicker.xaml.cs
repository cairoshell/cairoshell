using CairoDesktop.ExtensionManager.Packaging;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Controls;

namespace CairoDesktop.ExtensionManager
{
    /// <summary>
    /// Chooses between the extensions offered by a repository. Shown within a CairoMessage.
    /// </summary>
    public partial class ExtensionPicker : UserControl
    {
        private readonly List<Choice> _choices;

        public IReadOnlyList<ExtensionPackage> SelectedPackages => _choices.Where(c => c.IsSelected).Select(c => c.Package).ToList();

        public ExtensionPicker(IEnumerable<ExtensionPackage> packages)
        {
            InitializeComponent();

            _choices = packages.Select(p => new Choice { Package = p }).ToList();
            PackageList.ItemsSource = _choices;
        }

        private class Choice
        {
            public ExtensionPackage Package { get; set; }

            public bool IsSelected { get; set; }
        }
    }
}
