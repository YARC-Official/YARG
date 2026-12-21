using System.Security.Cryptography;
using System.Text.Json;
using System.Globalization;
using YARG.Core.Chart;
using YARG.Core.Engine;
using YARG.Core.Engine.Vocals;
using YARG.Core.Engine.Vocals.Engines;
using YARG.Core.Game;
using YARG.Core.Input;

namespace YARG.Core.UnitTests.Replays;

internal static class VocalGoldenTestSupport
{
    internal sealed record Session(VocalsEngine Engine, InstrumentDifficulty<VocalNote> RegistrationTrack,
        int RegistrationIndex, RockMeterPreset RockMeterPreset, IReadOnlyList<GameInput> Inputs);

    internal static JsonElement Run(SongChart chart, IReadOnlyList<Session> sessions,
        IReadOnlyList<double> updateTimes)
    {
        var manager = new EngineManager();
        var events = new List<string>();
        int[] inputPositions = new int[sessions.Count];

        for (int slot = 0; slot < sessions.Count; slot++)
        {
            var session = sessions[slot];
            var engine = session.Engine;
            manager.Register(engine, session.RegistrationTrack, session.RegistrationIndex, chart, session.RockMeterPreset);
            engine.SetSpeed(engine.BaseParameters.SongSpeed);
            engine.Reset();
            TraceEvents(engine, slot, events);
        }

        manager.InitializeHappiness(noFail: true);
        manager.StarScoreThresholds = EngineManager.GetStarScoreCutoffs(manager.Engines);
        foreach (double time in updateTimes)
        {
            for (int slot = 0; slot < sessions.Count; slot++)
            {
                var session = sessions[slot];
                for (; inputPositions[slot] < session.Inputs.Count; inputPositions[slot]++)
                {
                    var input = session.Inputs[inputPositions[slot]];
                    if (input.Time > time)
                    {
                        break;
                    }
                    session.Engine.QueueInput(ref input);
                }
            }

            manager.UpdateEngines(time);
            manager.Score = sessions.Sum(session => session.Engine.BaseStats.TotalScore + session.Engine.BaseStats.BandBonusScore);
            manager.UpdateStars();
        }

        return JsonSerializer.SerializeToElement(new
        {
            Players = sessions.Select((session, slot) => new
            {
                Registration = new
                {
                    manager.Engines[slot].EngineId,
                    manager.Engines[slot].HarmonyIndex,
                    Instrument = manager.Engines[slot].Instrument.ToString(),
                    StarPower = manager.Engines[slot].StarPowerPresenceStatus.ToString(),
                    PhraseTicks = session.RegistrationTrack.Notes.Select(phrase => phrase.Tick).ToArray(),
                    StarPowerTicks = session.RegistrationTrack.Phrases.Where(phrase => phrase.Type == PhraseType.StarPower)
                        .Select(phrase => phrase.Tick).ToArray(),
                    Parts = session.RegistrationTrack.Notes.SelectMany(phrase => phrase.ChildNotes)
                        .Select(note => note.HarmonyPart).Distinct().ToArray(),
                },
                session.Engine.BaseScore,
                session.Engine.BaseNoteScore,
                session.Engine.StarScoreThresholds,
                Stats = Stats(session.Engine.EngineStats),
            }),
            Band = new
            {
                manager.Score,
                manager.BandMultiplier,
                manager.Stars,
                manager.StarScoreThresholds,
            },
            Events = events,
        });
    }

    internal static JsonElement StatsSnapshot(VocalsStats stats) => JsonSerializer.SerializeToElement(Stats(stats));

    private static object Stats(VocalsStats stats) => new
    {
        stats.CommittedScore, stats.PendingScore, stats.NoteScore, stats.SustainScore,
        stats.MultiplierScore, stats.BandBonusScore, stats.Combo, stats.MaxCombo,
        stats.ScoreMultiplier, stats.BandMultiplier, stats.NotesHit, stats.TotalNotes,
        stats.StarPowerTickAmount, stats.TotalStarPowerTicks, TimeInStarPower = Math.Round(stats.TimeInStarPower, 9),
        stats.StarPowerWhammyTicks, stats.StarPowerActivationCount, stats.IsStarPowerActive,
        stats.StarPowerPhrasesHit, stats.TotalStarPowerPhrases, stats.StarPowerRevives,
        stats.SoloBonuses, stats.CodaBonuses, stats.StarPowerScore, stats.AverageMultiplier,
        stats.TicksHit, stats.TicksMissed, stats.HasCarryNote, stats.Stars,
    };

    private static void TraceEvents(VocalsEngine engine, int slot, List<string> events)
    {
        void Record(string kind, string detail) =>
            events.Add(FormattableString.Invariant($"{slot} {engine.CurrentTick} {kind} {detail}"));

        engine.OnPhraseHit += (fraction, hit, last) => Record("phrase",
            FormattableString.Invariant($"{fraction:0.#########} {hit} {last} carry={engine.EngineStats.HasCarryNote}"));
        engine.OnNoteHit += (_, note) =>
        {
            if (note.IsPercussion)
                Record("percussion-hit", note.Tick.ToString(CultureInfo.InvariantCulture));
        };
        engine.OnNoteMissed += (_, note) =>
        {
            if (note.IsPercussion)
                Record("percussion-miss", note.Tick.ToString(CultureInfo.InvariantCulture));
        };
        engine.OnStarPowerPhraseHit += note => Record("sp-hit", note.Tick.ToString(CultureInfo.InvariantCulture));
        engine.OnStarPowerPhraseMissed += note => Record("sp-miss", note.Tick.ToString(CultureInfo.InvariantCulture));
        engine.OnStarPowerStatus += active => Record("sp-active", active.ToString());
        if (engine is PartyVocalsCoordinatorEngine coordinator)
        {
            coordinator.OnPartyVocalsPhrase += (grade, parts, _) => Record("part-grade", $"{grade} "
                + string.Join(",", parts.Select(part => FormattableString.Invariant($"{part.PartIndex}={part.Meter:0.#########}"))));
        }
    }

    internal static string Fingerprint(Action<BinaryWriter> write)
    {
        using var bytes = new MemoryStream();
        using var writer = new BinaryWriter(bytes);
        write(writer);
        writer.Flush();
        return Convert.ToHexString(SHA256.HashData(bytes.ToArray()));
    }

    internal static string InputFingerprint(IEnumerable<GameInput> inputs) => Fingerprint(writer =>
    {
        foreach (var input in inputs)
        {
            writer.Write(input.Time);
            writer.Write(input.Action);
            writer.Write(input.Integer);
        }
    });
}