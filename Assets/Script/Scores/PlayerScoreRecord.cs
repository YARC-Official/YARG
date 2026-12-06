using System;
using SQLite;
using YARG.Core;
using YARG.Core.Game;
using VocalSelection = YARG.Core.Chart.VocalChartSelection;

namespace YARG.Scores
{
    [Table("PlayerScores")]
    public class PlayerScoreRecord
    {
        // DO NOT change any of these field names
        // without changing the SQL queries!

        [PrimaryKey, AutoIncrement]
        public int Id { get; set; }

        [Indexed]
        public int GameRecordId { get; set; }

        [Indexed]
        public Guid PlayerId { get; set; }

        [Indexed]
        public Instrument Instrument { get; set; }
        public Difficulty Difficulty { get; set; }

        // Null for older records whose effective chart was not recorded.
        public Instrument? VocalChartSource { get; set; }

        // The full cooperative score category. Earlier rows only recorded the chart family.
        public VocalSelection? VocalChartSelection { get; set; }

        public Guid EnginePresetId { get; set; }

        public int        Score { get; set; }
        public StarAmount Stars { get; set; }

        public int  NotesHit    { get; set; }
        public int  NotesMissed { get; set; }
        public bool IsFc        { get; set; }
        public bool IsReplay    { get; set; }

        /// <remarks>
        /// This property was added afterwards, so it is nullable.
        /// Use <see cref="GetPercent"/> to get the actual percent value.
        /// </remarks>
        public float? Percent { get; set; }

        public VocalSelection? GetEffectiveVocalChartSelection()
        {
            if (Instrument != Instrument.PartyVocals)
                return null;

            if (!VocalChartSelection.HasValue)
                return SelectionForSource(VocalChartSource);

            return VocalChartSelection.Value is >= VocalSelection.Harmonies and <= VocalSelection.Harm3
                ? VocalChartSelection : null;
        }

        public Instrument GetDisplayInstrument()
        {
            return GetEffectiveVocalChartSelection() == VocalSelection.Solo ? Instrument.Vocals : Instrument;
        }

        internal static VocalSelection? SelectionForSource(Instrument? source) => source switch
        {
            Instrument.Vocals => VocalSelection.Solo,
            Instrument.Harmony => VocalSelection.Harmonies,
            _ => null,
        };

        public float GetPercent()
        {
            return Percent
                ?? (float) NotesHit / (NotesHit + NotesMissed);
        }
    }
}