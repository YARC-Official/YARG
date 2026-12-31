using YARG.Core.Chart;

namespace YARG.Scores
{
    public class PlayCountRecord
    {
        public byte[] SongChecksum { get; set; }
        public int    Count        { get; set; }
        public VocalChartSelection? VocalChartSelection { get; set; }
    }
}