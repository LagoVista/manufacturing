// --- BEGIN CODE INDEX META (do not edit) ---
// ContentHash: 3f088858d23eedbd22d860766a44aa167c42a1b89bfce49abc84ea181b63ab10
// IndexVersion: 2
// --- END CODE INDEX META ---
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;

namespace LagoVista.PickAndPlace.App.Controls.PickAndPlace
{
    /// <summary>
    /// Interaction logic for ComponentPackageEditor.xaml
    /// </summary>
    public partial class ComponentPackageEditor : UserControl
    {
        private void ClearInspectionProfile_Click(object sender, RoutedEventArgs e)
        {
            var package = (DataContext as LagoVista.PickAndPlace.Interfaces.ViewModels.PickAndPlace.IFeederViewModel)?.CurrentComponentPackage
                ?? (DataContext as LagoVista.PickAndPlace.Interfaces.ViewModels.PickAndPlace.IJobManagementViewModel)?.CurrentComponentPackage;
            if (package?.PartInspectionVisionProfile == null) return;
            if (MessageBox.Show(Window.GetWindow(this),
                $"Clear the custom part inspection profile for {package.Name}? This affects every component using this package. Save Package to persist.",
                "Clear inspection profile", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            package.PartInspectionVisionProfile = null;
        }

        public ComponentPackageEditor()
        {
            InitializeComponent();
        }
    }
}
