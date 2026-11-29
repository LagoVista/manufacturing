// --- BEGIN CODE INDEX META (do not edit) ---
// ContentHash: c52c3724562e13e9c0b10ad0c35cb9e58711b3fc6c75d3f1a5a1ebf0c059a74d
// IndexVersion: 2
// --- END CODE INDEX META ---
using LagoVista.Core.Attributes;
using LagoVista.Core.Interfaces;
using LagoVista.Core.Models;
using LagoVista.Core.Models.Drawing;
using LagoVista.Core.Validation;
using LagoVista.Manufacturing.Models.Resources;
using LagoVista.UserAdmin.Models.Orgs;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace LagoVista.Manufacturing.Models
{

    public enum FeederRotations
    {
        [EnumLabel(AutoFeeder.FeederRotation0, ManufacturingResources.Names.TapeRotation_0, typeof(ManufacturingResources))]
        Zero,
        [EnumLabel(AutoFeeder.FeederRotation90, ManufacturingResources.Names.TapeRotation_90, typeof(ManufacturingResources))]
        Ninety,
        [EnumLabel(AutoFeeder.FeederRotationMinus90, ManufacturingResources.Names.TapeRotation_Minus90, typeof(ManufacturingResources))]
        MinusNinety,
        [EnumLabel(AutoFeeder.FeederRotation180, ManufacturingResources.Names.TapeRotation_180, typeof(ManufacturingResources))]
        OneEighty
    }

    public enum FeederProtocols
    {
        [EnumLabel(AutoFeeder.FeederProtocol_Phonton, ManufacturingResources.Names.FeederProtocol_Photon, typeof(ManufacturingResources))]
        Phonton,

        [EnumLabel(AutoFeeder.FeederProtocol_Other, ManufacturingResources.Names.FeederProtocol_Other, typeof(ManufacturingResources))]
        Other
    }

    [EntityDescription(ManufacutringDomain.Manufacturing, ManufacturingResources.Names.AutoFeeder_Title, ManufacturingResources.Names.AutoFeeder_Description,
            ManufacturingResources.Names.AutoFeeder_Description, EntityDescriptionAttribute.EntityTypes.CircuitBoards, ResourceType: typeof(ManufacturingResources), 
            Icon: "icon-pz-searching-2", Cloneable: true,
            SaveUrl: "/api/mfg/autofeeder", GetUrl: "/api/mfg/autoFeeder/{id}", GetListUrl: "/api/mfg/autofeeders", FactoryUrl: "/api/mfg/autofeeder/factory",
            DeleteUrl: "/api/mfg/autofeeder/{id}", ListUIUrl: "/mfg/feeders", EditUIUrl: "/mfg/feeder/{id}", CreateUIUrl: "/mfg/feeder/add")]
    public class AutoFeeder : MfgModelBase, IValidateable, IFormDescriptor, IFormDescriptorAdvanced, IFormDescriptorAdvancedCol2, ISummaryFactory, IIDEntity
    {

        public const string FeederRotation0 = "zero";
        public const string FeederRotation90 = "ninety";
        public const string FeederRotationMinus90 = "minusninety";
        public const string FeederRotation180 = "oneeighty";

        public const string FeederProtocol_Phonton = "photon";
        public const string FeederProtocol_Other = "other";

        public AutoFeeder()
        {
            Icon = "icon-pz-searching-2";
        }

        [FormField(LabelResource: ManufacturingResources.Names.Feeder_FeederId, HelpResource:ManufacturingResources.Names.Feeder_FeederId_Help, 
            FieldType: FieldTypes.Text, ResourceType: typeof(ManufacturingResources))]
        public string FeederId { get; set; }

        [FormField(LabelResource: ManufacturingResources.Names.Feeder_Slot, FieldType: FieldTypes.Integer, ResourceType: typeof(ManufacturingResources))]
        public int Slot { get; set; }       

        private Point2D<double> _pickLocation;
        [FormField(LabelResource: ManufacturingResources.Names.Feeder_PickLocation, FieldType: FieldTypes.Point2D, ResourceType: typeof(ManufacturingResources))]
        public Point2D<double> PickLocation
        {
            get => _pickLocation;
            set => Set(ref _pickLocation, value);
        }

        private double? _pickHeight;
        [FormField(LabelResource: ManufacturingResources.Names.Feeder_PickHeight, FieldType: FieldTypes.Decimal, ResourceType: typeof(ManufacturingResources))]
        public double? PickHeight 
        {
            get => _pickHeight;
            set => Set(ref _pickHeight, value == 0 ? (double?)null : value);
        }

        private int _partCount;
        [FormField(LabelResource: ManufacturingResources.Names.Feeder_PartCount, FieldType: FieldTypes.Decimal, ResourceType: typeof(ManufacturingResources))]
        public int PartCount
        {
            get => _partCount;
            set => Set(ref _partCount, value);
        }

        [FormField(LabelResource: ManufacturingResources.Names.Feeder_OriginalTemplate, FieldType: FieldTypes.EntityHeaderPicker, IsRequired: false, IsUserEditable: false, ResourceType: typeof(ManufacturingResources))]
        public EntityHeader OriginalTemplate { get; set; }

        [FormField(LabelResource: ManufacturingResources.Names.Feeder_Machine, WaterMark: ManufacturingResources.Names.Feeder_Machine_Select, EntityHeaderPickerUrl: "/api/mfg/machines", FieldType: FieldTypes.EntityHeaderPicker, ResourceType: typeof(ManufacturingResources))]
        public EntityHeader Machine { get; set; }

        private EntityHeader<TapeSizes> _tapeSize;
        [FormField(LabelResource: ManufacturingResources.Names.ComponentPackage_TapeSize, FieldType: FieldTypes.Picker, EnumType: typeof(TapeSizes),
            WaterMark: ManufacturingResources.Names.ComponentPackage_TapeSize_Select, IsRequired: true, ResourceType: typeof(ManufacturingResources))]
        public EntityHeader<TapeSizes> TapeSize
        {
            get => _tapeSize;
            set => Set(ref _tapeSize, value);
        }

        [FormField(LabelResource: ManufacturingResources.Names.Feeder_Protocol, FieldType: FieldTypes.Picker, EnumType: typeof(FeederProtocols),
            WaterMark: ManufacturingResources.Names.Feeder_Protocol_Select, IsRequired: true, ResourceType: typeof(ManufacturingResources))]
        public EntityHeader<FeederProtocols> Protocol { get; set; }

        [FormField(LabelResource: ManufacturingResources.Names.Feeder_AdvanceGCode, HelpResource: ManufacturingResources.Names.Feeder_AdvanceGCode_Help, FieldType: FieldTypes.Text, IsRequired: false, ResourceType: typeof(ManufacturingResources))]
        public string AdvanceGCode { get; set; }

        private EntityHeader<FeederRotations> _tapeAngle;
        [FormField(LabelResource: ManufacturingResources.Names.Feeder_Rotation, FieldType: FieldTypes.Picker, EnumType:typeof(FeederRotations), IsRequired:true, 
            WaterMark:ManufacturingResources.Names.Feeder_Rotation_Select, ResourceType: typeof(ManufacturingResources))]
        public EntityHeader<FeederRotations> Rotation
        {
            get => _tapeAngle;
            set => Set(ref _tapeAngle, value);
        }

        [FormField(LabelResource: ManufacturingResources.Names.Common_Color, FieldType: FieldTypes.Color, ResourceType: typeof(ManufacturingResources))]
        public string Color
        {
            get; set;
        } = "#000000";


        Size3D _size = new Size3D(135, 76, 15);
        [FormField(LabelResource: ManufacturingResources.Names.Feeder_Size, HelpResource:ManufacturingResources.Names.AutoFeeder_Size_Help, FieldType: FieldTypes.Point3DSize, ResourceType: typeof(ManufacturingResources))]
        public Size3D Size
        {
            get => _size;
            set => Set(ref _size, value);
        }

        Point3D<double> _originOffset = new Point3D<double>();
        [FormField(LabelResource: ManufacturingResources.Names.Feeder_OriginOffset, HelpResource: ManufacturingResources.Names.Feeder_OriginOffset_Help, 
            FieldType: FieldTypes.Point3D, IsRequired: true, ResourceType: typeof(ManufacturingResources))]
        public Point3D<double> OriginOffset
        {
            get => _originOffset;
            set => Set(ref _originOffset, value);
        }

        Point2D<double> _pickOffset;
        [FormField(LabelResource: ManufacturingResources.Names.AutoFeeder_PickOffsetFromFiducial, FieldType: FieldTypes.Point2D,
           HelpResource: ManufacturingResources.Names.AutoFeeder_PickOffsetFromFiducial_Help, ResourceType: typeof(ManufacturingResources))]
        public Point2D<double> PickOffset
        {
            get => _pickOffset;
            set => Set(ref _pickOffset, value);
        }

        // Optional measured tape reference relative to the calibrated landmark.
        // Legacy feeders without a reference require calibration before validation.
        public Point2D<double> TapeHoleOffset { get; set; }
        public string TapeCalibrationComponentId { get; set; }
        public string TapeCalibrationFeederId { get; set; }
        public int? TapeCalibrationSlot { get; set; }
        public FeederRotations? TapeCalibrationRailRotation { get; set; }
        public Point2D<double> TapeCalibrationFiducialOffset { get; set; }

        // Supervised V1 occupancy references; not inventory or pick permission.
        public string PocketPresenceContext { get; set; }
        public double[] PocketOccupiedAppearance { get; set; }
        public double[] PocketEmptyAppearance { get; set; }

        Point2D<double> _fiducialOffset;
        [FormField(LabelResource: ManufacturingResources.Names.Feeder_FiducialOffsetFromSlotOriign, FieldType: FieldTypes.Point2D,
           HelpResource: ManufacturingResources.Names.Feeder_FiducialOffsetFromSlotOriign_Help, ResourceType: typeof(ManufacturingResources))]
        public Point2D<double> FiducialOffset
        {
            get => _fiducialOffset;
            set => Set(ref _fiducialOffset, value);
        }

        private EntityHeader<Component> _component;
        [FormField(LabelResource: ManufacturingResources.Names.Component_Title, FieldType: FieldTypes.Custom, CustomFieldType: "componentpicker", ResourceType: typeof(ManufacturingResources))]
        public EntityHeader<Component> Component
        {
            get => _component;
            set => Set(ref _component, value);
        }

        public List<string> GetFormFields()
        {
            return new List<string>()
            {
                nameof(Name),
                nameof(Key),
                nameof(Component),
                nameof(FeederId),
                nameof(PartCount),
                nameof(TapeSize),
                nameof(Rotation),
            };
        }


        public AutoFeederSummary CreateSummary()
        {
            return new AutoFeederSummary()
            {
                Id = Id,
                Name = Name,
                Icon = Icon,
                Description = Description,
                Key = Key,
                IsPublic = IsPublic,
                Component = Component?.Text,
                ComponentId = Component?.Id,
                ComponentKey = Component?.Key,
                FeederId = FeederId,
                Slot = Slot, 
                TapeSize = TapeSize.Text,               
            };
        }

        Core.Interfaces.ISummaryData ISummaryFactory.CreateSummary()
        {
            return CreateSummary();
        }

        public List<string> GetAdvancedFieldsCol2()
        {
            return new List<string>()
            {
                nameof(Machine),
                nameof(Slot),
                nameof(Size),
                nameof(OriginOffset),
                nameof(PickOffset),
                nameof(FiducialOffset),
                nameof(PickLocation),
                nameof(PickHeight),
              };
        }

        public List<string> GetAdvancedFields()
        {
            return new List<string>()
            {
                nameof(Name),
                nameof(Key),
                nameof(FeederId),
                nameof(Component),
                nameof(PartCount),
                nameof(TapeSize),
                nameof(Protocol),
                nameof(Color),
                nameof(Protocol),
                nameof(AdvanceGCode),
                nameof(Rotation),
                nameof(Description)
            };
        }
    }

    [EntityDescription(ManufacutringDomain.Manufacturing, ManufacturingResources.Names.AutoFeeder_Title, ManufacturingResources.Names.AutoFeeder_Description,
            ManufacturingResources.Names.AutoFeeder_Description, EntityDescriptionAttribute.EntityTypes.CircuitBoards, ResourceType: typeof(ManufacturingResources), Icon: "icon-pz-stamp-2", Cloneable: true,
            SaveUrl: "/api/mfg/feeder", GetUrl: "/api/mfg/feeder/{id}", GetListUrl: "/api/mfg/feeders", FactoryUrl: "/api/mfg/feeder/factory",
            DeleteUrl: "/api/mfg/feeder/{id}", ListUIUrl: "/mfg/feeders", EditUIUrl: "/mfg/feeder/{id}", CreateUIUrl: "/mfg/feeder/add")]
    public class AutoFeederSummary : SummaryData
    {
        public string ComponentId { get; set; }
        public string ComponentKey { get; set; }
        public string Component { get; set; }
        public int Slot { get; set; }
        public string FeederId { get; set; }
        public string TapeSize { get; set; }
    }
}
