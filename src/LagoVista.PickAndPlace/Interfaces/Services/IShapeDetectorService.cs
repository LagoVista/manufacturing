// --- BEGIN CODE INDEX META (do not edit) ---
// ContentHash: 6ab3cb2673bca00cccb08848449780b9b31bb6afbd0ce44fd7aa510a61dd3f0c
// IndexVersion: 2
// --- END CODE INDEX META ---
using LagoVista.Manufacturing.Models;
using LagoVista.PickAndPlace.Models;
using NLog.Filters;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;

namespace LagoVista.PickAndPlace.Interfaces.Services
{
    public interface IShapeDetectorService<T> where T : class, IDisposable
    {
        T PerformShapeDetection(IMVImage<T> image, MachineCamera camera, Size size, bool? feederBarcodeVertical = null, ComponentRectangleExpectation componentExpectation = null);

        // Sampled from the same processed frame as the barcode overlay.
        byte[] LatestFeederBarcodeSignal { get; }
        string LatestCalibrationDiscDiagnostic { get; }
        HeldPartPose LatestHeldPartPose { get; }

        // In-session only; called after a 24-frame, head-stable nozzle tune.
        // Does not persist a diameter to the shared camera vision profile.
        void RegisterVerifiedNozzleOpening(string nozzleIdentity,
            double diameterMm, double pixelsPerMm);

        IEnumerable<MVLocatedCircle> FoundCircles { get; }
        IEnumerable<MVLocatedRectangle> FoundRectangles { get; }
        IEnumerable<MVLocatedCorner> FoundCorners { get; }

        void Reset();
    }
}
