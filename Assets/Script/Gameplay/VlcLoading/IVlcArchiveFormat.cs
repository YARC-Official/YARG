#if UNITY_EDITOR || UNITY_STANDALONE
namespace YARG.Gameplay.VlcLoading
{
    /// <summary>
    /// A kind of archive VideoLAN ships nightlies in. <see cref="ExtractionResult.BadArchive"/> is for one
    /// that can never extract, and <see cref="ExtractionResult.CouldNotExtract"/> for a problem on this
    /// machine, worth trying again.
    /// </summary>
    internal interface IVlcArchiveFormat
    {
        string Extension { get; }
        ExtractionResult Extract(string archive, string dest, out string error);
        void RemoveTree(string path);
    }

    internal enum ExtractionResult
    {
        Extracted,
        BadArchive,
        CouldNotExtract,
    }
}
#endif
