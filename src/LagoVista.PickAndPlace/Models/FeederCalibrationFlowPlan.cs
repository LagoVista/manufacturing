using LagoVista.Manufacturing.Models;
using System;
using System.Collections.Generic;
using System.Linq;

namespace LagoVista.PickAndPlace.Models
{
    /// <summary>
    /// Preflight planning only. All installed component rows are enumerated
    /// before any motion. No row or inventory record is modified by this plan.
    /// </summary>
    public static class FeederCalibrationFlowPlan
    {
        public static List<StripFeederRow> InstalledRows(StripFeeder feeder)
        {
            if (feeder == null)
                throw new ArgumentNullException(nameof(feeder));
            return (feeder.Rows ?? new List<StripFeederRow>())
                .Where(row => row != null && row.Component != null &&
                    !String.IsNullOrWhiteSpace(row.Component.Id.ToString()) &&
                    row.Status?.Value != StripFeederRowStatuses.Empty)
                .OrderBy(row => row.RowIndex)
                .ToList();
        }

        public static bool ValidRowParameters(int count, int index, int maximum) =>
            count >= 1 && count <= maximum && index >= 1 && index <= count;

        public static List<FeederCalibrationFlowStep> Steps(StripFeeder feeder,
            StripFeederCalibrationScope scope = StripFeederCalibrationScope.Full, StripFeederRow selected = null)
        {
            var items = new List<FeederCalibrationFlowStep>();
            void Add(string title, string key, int? rowIndex = null) =>
                items.Add(new FeederCalibrationFlowStep {
                    Number = items.Count + 1, Title = title,
                    StepKey = key, RowIndex = rowIndex
                });

            if (scope == StripFeederCalibrationScope.Full)
            {
                Add("Move to calculated feeder origin", "approach-origin");
                Add("Find and save feeder origin", "center-fiducial");
                Add("Read barcode and confirm feeder ID", "barcode");
            }

            foreach (var row in InstalledRows(feeder).Where(row => scope == StripFeederCalibrationScope.Full || ReferenceEquals(row, selected)))
            {
                var prefix = $"Tape {row.RowIndex}";
                if (scope != StripFeederCalibrationScope.InspectCurrentPart)
                {
                    Add(prefix + " · First reference hole (feed start)", "first-tape-hole", row.RowIndex);
                    Add(prefix + " · Second reference hole", "last-tape-hole", row.RowIndex);
                }
                Add(prefix + " · Find and save current component", "verify-current-part", row.RowIndex);
                if (scope == StripFeederCalibrationScope.InspectCurrentPart)
                    continue;
                if (row.CurrentPartIndex > 1)
                {
                    Add(prefix + " · Previous pocket empty", "verify-previous-empty", row.RowIndex);
                }
                else if (row.CurrentPartIndex == 1)
                {
                    items.Add(new FeederCalibrationFlowStep
                    {
                        Number = items.Count + 1,
                        Title = prefix + " · Previous pocket empty (not applicable — first pocket)",
                        StepKey = "previous-pocket-not-applicable",
                        RowIndex = row.RowIndex,
                        Status = "Not applicable",
                        Detail = "The current part is in pocket 1; there is no preceding pocket."
                    });
                }
            }

            return items;
        }
    }
}
