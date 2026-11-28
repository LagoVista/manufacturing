using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Emgu.CV;
using Emgu.CV.CvEnum;
using Emgu.CV.Structure;
using LagoVista.Manufacturing.Models;
using LagoVista.PickAndPlace.Models;
using LagoVista.PickAndPlace.App.Services;
using LagoVista.PickAndPlace.App.MachineVision;

namespace LagoVista.PickAndPlace.App.Views
{
    public partial class RectangleTuningWindow : Window
    {
        private readonly ImageCaptureService _capture;
        private byte[] _raw;
        private VisionProfile _profile;
        private double _scale;
        private bool _mirrorX, _mirrorY;
        public RectangleTuningWindow(ImageCaptureService capture)
        {
            _capture = capture;
            InitializeComponent();
            PocketBox.IsChecked = capture.CameraType == CameraTypes.Position;
            var expected = capture.RectangleTuningExpectation;
            if(expected != null)
            {
                PocketBox.IsChecked=expected.IsPocket;
                LengthBox.Text=expected.LongMm.ToString("F2");
                WidthBox.Text=expected.ShortMm.ToString("F2");
            }
            Status.Text = "Capture a stationary frame, then enter or verify the package or tape-pocket dimensions.";
        }

        private static VisionProfile CopyProfile(VisionProfile p) => new VisionProfile
        {
            Invert=p.Invert, ApplyMask=p.ApplyMask, TargetImageRadius=p.TargetImageRadius,
            UseBlurredImage=p.UseBlurredImage, GausianKernellSize=p.GausianKernellSize,
            GaussianSigma=p.GaussianSigma, UseCannyEdgeDetection=p.UseCannyEdgeDetection,
            CannyLowThreshold=p.CannyLowThreshold, CannyApetureSize=p.CannyApetureSize,
            CannyGradient=p.CannyGradient, ThresholdEdgeDetection=p.ThresholdEdgeDetection
        };

        private async void Capture_Click(object sender,RoutedEventArgs e)
        {
            CaptureButton.IsEnabled=false; SweepButton.IsEnabled=false; SaveButton.IsEnabled=false;
            _raw=null; Trials.ItemsSource=null; Raw.Source=null; Processed.Source=null;
            try
            {
                var camera=_capture.Camera;
                var profile=_capture.Profile;
                if(camera==null || profile==null) throw new InvalidOperationException("No active camera/profile.");
                var snapshot=CopyProfile(profile);
                var scale=camera.EffectivePixelsPerMM;
                var mx=camera.MirrorXAxis; var my=camera.MirrorYAxis;
                var r=await _capture.CaptureRectangleTuningFrameAsync();
                if(!r.Successful) throw new InvalidOperationException(r.ErrorMessage);
                if(!ReferenceEquals(camera,_capture.Camera) || !ReferenceEquals(profile,_capture.Profile) ||
                    Math.Abs(scale-camera.EffectivePixelsPerMM)>0.0001 || mx!=camera.MirrorXAxis || my!=camera.MirrorYAxis)
                    throw new InvalidOperationException("Camera context changed; capture again.");
                _raw=r.Result; _profile=snapshot; _scale=scale; _mirrorX=mx; _mirrorY=my;
                Raw.Source=Decode(_raw); CannyBox.IsChecked=snapshot.UseCannyEdgeDetection;
                Status.Text=$"{camera.Name} / {profile.Key} / {_scale:F2} px/mm. Verify dimensions; sweep 8..248.";
                SweepButton.IsEnabled=true; SaveButton.IsEnabled=true;
            }
            catch(Exception ex) { Status.Text=ex.Message; }
            finally { CaptureButton.IsEnabled=true; }
        }

        private void Save_Click(object sender,RoutedEventArgs e)
        {
            if(_raw==null) return;
            var dialog=new Microsoft.Win32.SaveFileDialog { Filter="PNG image|*.png",FileName="rectangle-raw.png" };
            try { if(dialog.ShowDialog(this)==true) File.WriteAllBytes(dialog.FileName,_raw); }
            catch(Exception ex) { Status.Text=ex.Message; }
        }

        private async void Sweep_Click(object sender,RoutedEventArgs e)
        {
            if(_raw==null) return;
            if(!double.TryParse(LengthBox.Text,NumberStyles.Float,CultureInfo.CurrentCulture,out var l) ||
                !double.TryParse(WidthBox.Text,NumberStyles.Float,CultureInfo.CurrentCulture,out var w) ||
                !double.IsFinite(l) || !double.IsFinite(w) || l<=0 || w<=0 ||
                !double.IsFinite(_scale) || _scale<=0 || !double.IsFinite(_profile.TargetImageRadius) || _profile.TargetImageRadius<=0)
            { Status.Text="Enter positive measured dimensions and use a calibrated camera with a valid search radius."; return; }
            var expectation=PocketBox.IsChecked==true ? ComponentRectangleExpectation.ForPocket("tuning",l,w,l,w)
                : new ComponentRectangleExpectation("tuning",l,w);
            var profile=CopyProfile(_profile); profile.UseCannyEdgeDetection=CannyBox.IsChecked==true;
            var bytes=_raw; var scale=_scale; var mx=_mirrorX; var my=_mirrorY;
            CaptureButton.IsEnabled=false; SweepButton.IsEnabled=false; Trials.ItemsSource=null; Processed.Source=null;
            try
            {
                Status.Text="Evaluating 31 thresholds on the same frame...";
                var rows=await Task.Run(()=>Evaluate(bytes,profile,scale,mx,my,expectation));
                var range=RectangleThresholdRange.Select(rows.Select(r=>r.Sample).ToList(),RectangleThresholdRange.SweepStep,!expectation.IsPocket);
                Trials.ItemsSource=rows;
                var selected=range==null ? rows.FirstOrDefault(r=>r.Sample!=null) : rows.First(r=>r.Threshold==range.Selected.Threshold);
                if(selected!=null) Trials.SelectedItem=selected;
                Status.Text=range==null ? "NO STABLE RANGE. Individual matches are not a verified result."
                    : $"Stable sampled range {range.Minimum}-{range.Maximum}/255; selected {range.Selected.Threshold}/255 ({range.Selected.Threshold*100.0/255:F1}%). Single-frame evidence only.";
            }
            catch(Exception ex) { Status.Text=ex.Message; }
            finally { CaptureButton.IsEnabled=true; SweepButton.IsEnabled=true; }
        }

        private static List<Trial> Evaluate(byte[] bytes,VisionProfile profile,double scale,bool mx,bool my,ComponentRectangleExpectation expectation)
        {
            using var color=new Mat(); CvInvoke.Imdecode(bytes,ImreadModes.Color,color);
            using var gray=new UMat(); CvInvoke.CvtColor(color,gray,ColorConversion.Bgr2Gray);
            if(mx) CvInvoke.Flip(gray,gray,FlipType.Horizontal);
            if(my) CvInvoke.Flip(gray,gray,FlipType.Vertical);
            if(profile.ApplyMask)
            {
                using var mask=new UMat(gray.Rows,gray.Cols,DepthType.Cv8U,1);
                mask.SetTo(new MCvScalar(0));
                CvInvoke.Circle(mask,new System.Drawing.Point(gray.Cols/2,gray.Rows/2),
                    Convert.ToInt32(profile.TargetImageRadius*scale),new MCvScalar(255),-1,LineType.AntiAlias);
                CvInvoke.BitwiseAnd(gray,gray,gray,mask);
            }
            if(profile.Invert) CvInvoke.BitwiseNot(gray,gray);
            var rows=new List<Trial>();
            using var edges=new UMat();
            foreach(var t in RectangleThresholdRange.SweepThresholds)
            {
                var rect=RectangleDetector.EvaluateThreshold(gray,edges,profile,scale,gray.Size,expectation,t,out var reason);
                using var preview=new UMat(); CvInvoke.CvtColor(edges,preview,ColorConversion.Gray2Bgr);
                RectangleThresholdSample sample=null;
                if(rect.HasValue)
                {
                    sample=RectangleDetector.ToSample(t,rect.Value,scale,gray.Size);
                    var points=rect.Value.GetVertices();
                    for(int j=0;j<4;j++) CvInvoke.Line(preview,System.Drawing.Point.Round(points[j]),System.Drawing.Point.Round(points[(j+1)%4]),new MCvScalar(0,255,0),2);
                }
                using var buffer=new Emgu.CV.Util.VectorOfByte(); CvInvoke.Imencode(".png",preview,buffer);
                rows.Add(new Trial(t,reason,sample,buffer.ToArray()));
            }
            return rows;
        }

        private static BitmapImage Decode(byte[] bytes)
        {
            using var stream=new MemoryStream(bytes);
            var img=new BitmapImage(); img.BeginInit(); img.CacheOption=BitmapCacheOption.OnLoad; img.StreamSource=stream; img.EndInit(); img.Freeze(); return img;
        }

        private void TrialChanged(object sender,SelectionChangedEventArgs e)
        {
            if(Trials.SelectedItem is Trial trial) Processed.Source=Decode(trial.Preview);
        }

        public sealed class Trial
        {
            public Trial(int threshold,string result,RectangleThresholdSample sample,byte[] preview)
            { Threshold=threshold; Result=result; Sample=sample; Preview=preview; }
            public int Threshold { get; }
            public string Result { get; }
            public RectangleThresholdSample Sample { get; }
            public byte[] Preview { get; }
            public string Length=>Sample?.Length.ToString("F3")??"";
            public string Width=>Sample?.Width.ToString("F3")??"";
            public string X=>Sample?.X.ToString("F3")??"";
            public string Y=>Sample?.Y.ToString("F3")??"";
            public string Angle=>Sample?.Angle.ToString("F2")??"";
        }
    }
}
