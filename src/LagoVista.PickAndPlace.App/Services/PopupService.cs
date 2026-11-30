// --- BEGIN CODE INDEX META (do not edit) ---
// ContentHash: 4163cb788356f76713d53e33f0244e6ef2f0570c75699a1e2251c986fb09e03b
// IndexVersion: 2
// --- END CODE INDEX META ---
using LagoVista.Core.Interfaces;
using LagoVista.Core.IOC;
using LagoVista.Core.PlatformSupport;
using LagoVista.Core.ViewModels;
using LagoVista.PickAndPlace.App.Controls.PickAndPlace;
using LagoVista.PickAndPlace.Interfaces.ViewModels.PickAndPlace;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;

namespace LagoVista.PickAndPlace.App.Services
{
    public class PopupService : IPopupServices, LagoVista.PickAndPlace.Models.IPocketOperatorConfirmation
    {
        public async Task<LagoVista.PickAndPlace.Models.PocketOperatorChoice> ConfirmPocketAsync(string location, bool expectEmpty)
        {
            // Run on the UI dispatcher, owned by the active calibration
            // window. Closing the dialog or pressing Escape is an abort.
            var app = Application.Current;
            if (app == null)
                return LagoVista.PickAndPlace.Models.PocketOperatorChoice.Abort;
            return await app.Dispatcher.InvokeAsync(() =>
            {
                var choice = LagoVista.PickAndPlace.Models.PocketOperatorChoice.Abort;
                // IsActive can be false for every application window when the
                // operator is looking at another program. Prefer the actual
                // running calibration modal, even when it is not active.
                var visible = app.Windows.OfType<Window>().Where(w => w.IsVisible).ToArray();
                var calibration = visible.Where(w =>
                    (w is FeederCalibrationProgressWindow &&
                        w.DataContext is IStripFeederViewModel strip && strip.FeederFlowRunning) ||
                    (w is AutoFeederCalibrationWindow &&
                        w.DataContext is IAutoFeederViewModel auto && auto.PlacementBusy))
                    .ToArray();
                var owner = calibration.FirstOrDefault(w => w.IsActive)
                    ?? calibration.FirstOrDefault()
                    ?? visible.FirstOrDefault(w => w.IsActive)
                    ?? app.MainWindow;
                var dialog = new Window
                {
                    Title = "Part detection - operator confirmation",
                    Width = 480,
                    SizeToContent = SizeToContent.Height,
                    ResizeMode = ResizeMode.NoResize,
                    WindowStyle = WindowStyle.ToolWindow,
                    ShowInTaskbar = false,
                    ShowActivated = true,
                    Topmost = true,
                    WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen
                };
                if (owner != null)
                    dialog.Owner = owner;

                var body = new System.Windows.Controls.StackPanel { Margin = new Thickness(18) };
                body.Children.Add(new System.Windows.Controls.TextBlock
                {
                    Text = location + (expectEmpty
                        ? "\n\nIs the previous pocket empty?\nYes - Empty completes the check. No - Occupied stops calibration.\nIf you cannot identify the pocket, choose Cancel."
                        : "\n\nCan you identify the intended pocket? Is a component present?\nYes = visible occupied pocket. No - Advance = visible empty pocket.\nIf you cannot identify the pocket, choose No - Abort."),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, 18),
                    FontSize = 15
                });
                var buttons = new System.Windows.Controls.StackPanel
                {
                    Orientation = System.Windows.Controls.Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Right
                };
                void Add(string label, LagoVista.PickAndPlace.Models.PocketOperatorChoice value, bool cancel = false)
                {
                    var button = new System.Windows.Controls.Button
                    {
                        Content = label,
                        MinWidth = 100,
                        Padding = new Thickness(10, 6, 10, 6),
                        Margin = new Thickness(6, 0, 0, 0),
                        IsCancel = cancel
                    };
                    button.Click += (_, __) => { choice = value; dialog.DialogResult = !cancel; };
                    buttons.Children.Add(button);
                }
                if (expectEmpty)
                {
                    Add("Yes - Empty", LagoVista.PickAndPlace.Models.PocketOperatorChoice.EmptyAdvance);
                    Add("No - Occupied", LagoVista.PickAndPlace.Models.PocketOperatorChoice.Present);
                    Add("Cancel", LagoVista.PickAndPlace.Models.PocketOperatorChoice.Abort, true);
                }
                else
                {
                    Add("Yes", LagoVista.PickAndPlace.Models.PocketOperatorChoice.Present);
                    Add("No - Advance", LagoVista.PickAndPlace.Models.PocketOperatorChoice.EmptyAdvance);
                    Add("No - Abort", LagoVista.PickAndPlace.Models.PocketOperatorChoice.Abort, true);
                }
                body.Children.Add(buttons);
                dialog.Content = body;
                dialog.Loaded += (_, __) => dialog.Activate();
                dialog.ShowDialog();
                return choice;
            });
        }

        public Task<bool> ConfirmAsync(string title, string prompt)
        {
            var tcs = new System.Threading.Tasks.TaskCompletionSource<bool>();

            Task.Run(() =>
            {
                var result = MessageBox.Show(prompt, title, MessageBoxButton.YesNo) == MessageBoxResult.Yes;
                tcs.SetResult(result);
            });

            return tcs.Task;
        }

        public Task<double?> PromptForDoubleAsync(string label, double? defaultvalue = 0, string help = "", bool isRequried = false)
        {
            var promptWindow = new UI.PromptDialog<decimal>();
            promptWindow.Title = label;
            promptWindow.Help = help;
            promptWindow.isRequired = isRequried;
            promptWindow.DoubleValue = defaultvalue;
            var result = promptWindow.ShowDialog();
            if (result.HasValue && result.Value)
            {
                return Task.FromResult(promptWindow.DoubleValue);
            }
            else
            {
                return Task.FromResult(defaultvalue);
            }
        }

        public Task<int?> PromptForIntAsync(string label, int? defaultvalue = 0, string help = "", bool isRequried = false)
        {
            var promptWindow = new UI.PromptDialog<int>();
            promptWindow.Title = label;
            promptWindow.Help = help;
            promptWindow.isRequired = isRequried;
            promptWindow.IntValue = defaultvalue;

            var result = promptWindow.ShowDialog();
            if (result.HasValue && result.Value)
            {
                return Task.FromResult(promptWindow.IntValue);
            }
            else
            {
                return Task.FromResult(defaultvalue);
            }
        }

        public Task<string> PromptForStringAsync(string label, string defaultvalue = "", string help = "", bool isRequried = false)
        {
            var tcs = new TaskCompletionSource<string>();
            var promptWindow = new UI.PromptDialog<string>();
            promptWindow.Title = label;
            promptWindow.Help = help;
            promptWindow.isRequired = isRequried;
            promptWindow.StringValue = defaultvalue;
            var result = promptWindow.ShowDialog();
            if (result.HasValue && result.Value)
            {
                return Task.FromResult(promptWindow.StringValue);
            }
            else
            {
                return Task.FromResult(defaultvalue);
            }
        }

        public Task ShowAsync(string message)
        {
            var tcs = new System.Threading.Tasks.TaskCompletionSource<object>();

            Task.Run(() =>
            {
                MessageBox.Show(message);
                tcs.SetResult(null);
            });

            return tcs.Task;
        }

        public Task ShowAsync(string title, string message)
        {
            var tcs = new System.Threading.Tasks.TaskCompletionSource<object>();

            var promptWindow = new UI.PromptDialog<string>();

            promptWindow.Title = title;
            promptWindow.Help = message;
            promptWindow.TextInputVisible = false;
            promptWindow.CancelButtonVisible = false;

            promptWindow.ShowDialog();
            tcs.SetResult(null);

            return tcs.Task;
        }

        private string _lastOpenDirectory;
        private string _lastSaveDirectory;

        public async Task<string> ShowOpenFileAsync(string fileMask = "")
        {
            if (String.IsNullOrEmpty(_lastOpenDirectory))
            {
                Object obj;
                if (SLWIOC.TryResolve(typeof(IStorageService), out obj))
                {
                    var storage = obj as IStorageService;
                    _lastOpenDirectory = await storage.GetKVPAsync<string>("LAST_BROWSED_OPEN_DIRECTORY");
                }
            }

            var openFileDialog = new OpenFileDialog();
            if (!String.IsNullOrEmpty(fileMask))
            {
                openFileDialog.Filter = fileMask;
            }
            else
            {
                openFileDialog.Filter = "All Files|*.*";
            }

            if (!String.IsNullOrEmpty(_lastOpenDirectory))
            {
                openFileDialog.InitialDirectory = _lastOpenDirectory;
            }
            else
            {
                openFileDialog.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            }

            var result = openFileDialog.ShowDialog();
            if (result.HasValue && result.Value)
            {
                var fn = openFileDialog.FileName;
                var fileInfo = new FileInfo(openFileDialog.FileName);
                _lastOpenDirectory = fileInfo.DirectoryName;
                Object obj;
                if (SLWIOC.TryResolve(typeof(IStorageService), out obj))
                {
                    var storage = obj as IStorageService;
                    await storage.StoreKVP("LAST_BROWSED_OPEN_DIRECTORY", _lastOpenDirectory);
                }

                return fn;
            }
            else
            {
                return null;
            }

        }

        public async Task<string> ShowSaveFileAsync(string defaultFileName = "", string fileMask = "")
        {
            if (String.IsNullOrEmpty(_lastSaveDirectory))
            {
                Object obj;
                if (SLWIOC.TryResolve(typeof(IStorageService), out obj))
                {
                    var storage = obj as IStorageService;
                    _lastSaveDirectory = await storage.GetKVPAsync<string>("LAST_BROWSED_SAVE_DIRECTORY");
                }
            }

            var saveFileDialog = new SaveFileDialog();
            if (!String.IsNullOrEmpty(fileMask))
            {
                saveFileDialog.Filter = fileMask;
            }
            else
            {
                saveFileDialog.Filter = "All Files|*.*";
            }

            if (!String.IsNullOrEmpty(_lastSaveDirectory))
            {
                saveFileDialog.InitialDirectory = _lastSaveDirectory;
            }
            else
            {
                saveFileDialog.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            }

            var result = saveFileDialog.ShowDialog();
            if (result.HasValue && result.Value)
            {
                var fn = saveFileDialog.FileName;
                var fileInfo = new FileInfo(saveFileDialog.FileName);
                _lastSaveDirectory = fileInfo.DirectoryName;
                Object obj;
                if (SLWIOC.TryResolve(typeof(IStorageService), out obj))
                {
                    var storage = obj as IStorageService;
                    await storage.StoreKVP("LAST_BROWSED_SAVE_DIRECTORY", _lastSaveDirectory);
                }

                return fn;
            }
            else
            {
                return null;
            }
        }

        private readonly Dictionary<Type, Type> _windows = new Dictionary<Type, Type>();

        public void RegisterWindow<TWindowInterface, TWindow>() where TWindowInterface : IModalWindow where TWindow : Window
        {
            _windows.Add(typeof(TWindowInterface), typeof(TWindow));
        }

        public Task<bool> ShowModalAsync<TModalWindow, TViewModel>(TViewModel viewModal) where TModalWindow : IModalWindow where TViewModel : IViewModel
        {
            var type = typeof(TModalWindow);

            var resultType = _windows[type];

            var instance = Activator.CreateInstance(resultType) as IModalWindow;

            var win = instance as Window;

            instance.DataContext = viewModal;
            instance.ViewModel = viewModal;
            instance.ForCreate = false;
            win.Owner = App.Current.MainWindow;
//            pcbWindow.PCBFilepath = ViewModel.Machine.PCBManager.ProjectFilePath;
            win.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            instance.ShowDialog();
            if (instance.DialogResult.HasValue && instance.DialogResult.Value)
            {
                return Task.FromResult(true);
            }

            return Task.FromResult(false);


        }
    }
}
