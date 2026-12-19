using Newtonsoft.Json;
using NUnit.Framework;
using YARG.Core.Game;
using YARG.Core.UnitTests.Replays;
using YARG.Core.Replays;

namespace YARG.Core.UnitTests.Game;

public class VocalProfileMigrationTests
{
    [TestCase(15, 40, 40, 0, 0, VocalBindingOrigin.LegacyVocals15, PartyVocalsChartPreference.Solo)]
    [TestCase(15, 41, 41, 0, 0, VocalBindingOrigin.LegacyVocals15, PartyVocalsChartPreference.Harmony)]
    [TestCase(15, 41, 41, 1, 0, VocalBindingOrigin.LegacyVocals15, PartyVocalsChartPreference.Harmony)]
    [TestCase(15, 41, 41, 2, 0, VocalBindingOrigin.LegacyVocals15, PartyVocalsChartPreference.Harmony)]
    [TestCase(15, 40, 41, 2, 0, VocalBindingOrigin.LegacyVocals15, PartyVocalsChartPreference.Harmony)]
    [TestCase(15, 42, 40, 1, 0, VocalBindingOrigin.LegacyVocals15, PartyVocalsChartPreference.Solo)]
    [TestCase(15, 42, 42, 2, 1, VocalBindingOrigin.LegacyVocals15, PartyVocalsChartPreference.Solo)]
    [TestCase(16, 42, 42, 2, 1, VocalBindingOrigin.LegacyParty16, PartyVocalsChartPreference.Solo)]
    public void NormalizesOldSavedVocalsWithBindingOrigin(int mode, int instrument, int preferredInstrument,
        int harmonyIndex, int chartPreference, VocalBindingOrigin origin, PartyVocalsChartPreference expected)
    {
        var id = Guid.Parse("e607c915-4f4d-4e66-bebe-43af34f84daf");
        var preset = Guid.Parse("dbd7f06b-2cf2-48e9-8cbb-af2e50944b16");
        string json = JsonConvert.SerializeObject(new
        {
            Id = id, Name = "Vocals fixture", GameMode = mode, CurrentInstrument = instrument,
            PreferredInstrument = preferredInstrument, HarmonyIndex = harmonyIndex,
            PartyVocalsChartPreference = chartPreference, InputCalibrationMilliseconds = -23,
            EnginePreset = preset, CurrentDifficulty = (int) Difficulty.Expert,
            CurrentModifiers = (ulong) Modifier.UnpitchedOnly,
        });
        var profile = JsonConvert.DeserializeObject<YargProfile>(json)!;

        Assert.That(VocalProfileMigration.NormalizeLive(profile), Is.True);

        var reopened = JsonConvert.DeserializeObject<YargProfile>(JsonConvert.SerializeObject(profile))!;
        VocalProfileMigration.NormalizeLive(reopened);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(reopened.GameMode, Is.EqualTo(GameMode.Vocals));
            Assert.That(reopened.CurrentInstrument, Is.EqualTo(Instrument.PartyVocals));
            Assert.That(reopened.PreferredInstrument, Is.EqualTo(Instrument.PartyVocals));
            Assert.That(reopened.VocalBindingOrigin, Is.EqualTo(origin));
            Assert.That(reopened.PartyVocalsChartPreference, Is.EqualTo(expected));
            Assert.That(reopened.HasValidInstrument, Is.True);
            Assert.That(reopened.Id, Is.EqualTo(id));
            Assert.That(reopened.Name, Is.EqualTo("Vocals fixture"));
            Assert.That(reopened.InputCalibrationMilliseconds, Is.EqualTo(-23));
            Assert.That(reopened.EnginePreset, Is.EqualTo(preset));
            Assert.That(reopened.CurrentModifiers, Is.EqualTo(Modifier.UnpitchedOnly));
            Assert.That(reopened.CurrentDifficulty, Is.EqualTo(Difficulty.Expert));
            Assert.That(reopened.HarmonyIndex, Is.EqualTo(harmonyIndex));
        }
    }

    [Test]
    public void NewlySelectedVocalsStartWithHarmoniesAndPersistTheirChoice()
    {
        var profile = new YargProfile();

        VocalProfileMigration.SelectVocals(profile);
        Assert.That(profile.PartyVocalsChartPreference, Is.EqualTo(PartyVocalsChartPreference.Harmony));
        Assert.That(profile.VocalBindingOrigin, Is.EqualTo(VocalBindingOrigin.New));
        profile.PartyVocalsChartPreference = PartyVocalsChartPreference.Solo;

        var reopened = JsonConvert.DeserializeObject<YargProfile>(JsonConvert.SerializeObject(profile))!;
        VocalProfileMigration.NormalizeLive(reopened);
        Assert.That(reopened.VocalBindingOrigin, Is.EqualTo(VocalBindingOrigin.New));
        Assert.That(reopened.PartyVocalsChartPreference, Is.EqualTo(PartyVocalsChartPreference.Solo));
    }

    [Test]
    public void BinaryProfileDecoderDoesNotInventLiveBindingOrigin()
    {
        var (result, _, data) = ReplayIO.TryDeserialize(
            VocalReplayCodecCompatibilityTests.FixturePath("v20-identities.replay"), default);
        Assert.That(result, Is.EqualTo(ReplayReadResult.Valid));
        Assert.That(data.Frames[2].Profile.GameMode, Is.EqualTo(GameMode.Vocals));
        Assert.That(data.Frames[4].Profile.GameMode, Is.EqualTo(GameMode.PartyVocals));
        Assert.That(data.Frames.Select(frame => frame.Profile.VocalBindingOrigin), Is.All.Null);
    }
}