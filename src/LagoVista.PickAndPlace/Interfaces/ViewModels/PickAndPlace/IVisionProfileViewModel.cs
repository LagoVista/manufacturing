// --- BEGIN CODE INDEX META (do not edit) ---
// ContentHash: 8eda82cabc60190edf627b3ccaf21a58a885a44be1d8ca74af636d1e9bc1fdb0
// IndexVersion: 2
// --- END CODE INDEX META ---
using LagoVista.Core.Commanding;
using LagoVista.Core.Models;
using LagoVista.Core.ViewModels;
using LagoVista.Manufacturing.Models;
using LagoVista.PickAndPlace.Models;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Text;

namespace LagoVista.PickAndPlace.Interfaces.ViewModels.PickAndPlace
{
    public interface IVisionProfileViewModel : IViewModel
    {
        VisionProfile Profile { get; }
        MachineCamera Camera { get; set; }
        string SelectedCameraDevicePath { get; set; }
        ObservableCollection<EntityHeader> CameraList { get; set; }

        string MeasuredMM { get; set; }
        string EffectiveCalibrationSummary { get; }

        RelayCommand SetPixelsPerMMCommand { get; }
        RelayCommand ClearProfilePixelsPerMMCommand { get; }
        RelayCommand SaveCommand { get; }
        RelayCommand AutoTuneNozzleCommand { get; }
        string NozzleTuneStatus { get; }
        RelayCommand PreviewTopLightCommand { get; }
        RelayCommand TurnOffTopLightCommand { get; }
        string TopLightPreviewStatus { get; }
        RelayCommand CopyVisionProfileFromDefaultCommand { get; }
        RelayCommand SetInspectionHeight { get; }
        EntityHeader CustomProfile { get; set; }
    }
}
