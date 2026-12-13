using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using YARG.Core.Game;
using YARG.Core.Game.Settings;
using YARG.Scores;
using YARG.Settings.Customization;

namespace YARG.Career
{
    public partial class TourPreset : BasePreset
    {
        public string Title;
        [SettingType(SettingType.String)]
        public string Description;
        [SettingType(SettingType.FileInfo)]
        [JsonConverter(typeof(JsonFileInfoConverter))]
        public FileInfo BackgroundImageName;
        [SettingType(SettingType.String)]
        public string Source;
        public int    Version = 1;

        // Built by the players, show by show (see CareerCustomTours).
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
        public bool CreateYourOwn;

        private readonly List<TourShow>          _shows;
        public           IReadOnlyList<TourShow> Shows => _shows;

        public TourPreset(Guid id, string title, string description, bool defaultPreset) : base(title, defaultPreset)
        {
            Id = id;
            Title = title;
            Description = description;
            _shows = new List<TourShow>();
        }

        public TourPreset(Guid id, string name, string description, string bgImage, bool defaultPreset, TourShow[] shows) : base(name, defaultPreset)
        {
            Id = id;
            Name = name;
            Description = description;
            _shows = shows?.ToList() ?? new List<TourShow>();

            BackgroundImageName = CreateFileInfo(bgImage);
        }

        // Tours saved by nightly builds name their shows "Shows"
        [JsonConstructor]
        public TourPreset(Guid id, string name, string description, string backgroundImageName, string source, bool defaultPreset,
            TourShow[] shows, TourShow[] tiers = null) : base(name, defaultPreset)
        {
            Id = id;
            Name = name;
            Description = description;
            BackgroundImageName = CreateFileInfo(backgroundImageName);
            Source = source;
            _shows = (shows ?? tiers)?.ToList() ?? new List<TourShow>();
        }

        private static FileInfo CreateFileInfo(string filename)
        {
            return string.IsNullOrWhiteSpace(filename) ? null : new FileInfo(System.IO.Path.GetFileName(filename));
        }

        /// <summary>
        /// Fire after a song completion has been committed for this career: re-evaluate progress from
        /// the raw rows and apply show unlock/completion changes. Scaffolding for now — the trigger
        /// is a direct call from the score path; an event from GameManager can replace it later.
        /// Returns the evaluation it applied, or null if there is no save.
        /// </summary>
        public CareerEvaluation SyncProgress(CareerDatabase careers, int careerSaveId)
        {
            if (careers is null || careerSaveId <= 0)
            {
                return null;
            }

            var snapshot = careers.LoadProgressSnapshot(careerSaveId);
            var evaluation = CareerEvaluation.Evaluate(this, snapshot);

            foreach (var showResult in evaluation.ShowResults)
            {
                if (showResult.Unlocked)
                {
                    careers.MarkShowUnlocked(careerSaveId, showResult.ShowId, showResult.ShowIndex);
                }

                if (showResult.Completed)
                {
                    careers.MarkShowCompleted(careerSaveId, showResult.ShowId);
                }
            }

            return evaluation;
        }

        public void AddShow(TourShow show)
        {
            if (show == null)
            {
                return;
            }

            _shows.Add(show);
        }

        public void InsertShow(int index, TourShow show)
        {
            if (show == null)
            {
                return;
            }

            if (index < 0)
            {
                index = 0;
            }

            if (index > _shows.Count)
            {
                index = _shows.Count;
            }

            _shows.Insert(index, show);
        }

        public bool RemoveShow(TourShow show)
        {
            return _shows.Remove(show);
        }

        public void RemoveShowAt(int index)
        {
            if (index >= 0 && index < _shows.Count)
            {
                _shows.RemoveAt(index);
            }
        }

        public void MoveShow(int fromIndex, int toIndex)
        {
            if (fromIndex < 0 || fromIndex >= _shows.Count || toIndex < 0 || toIndex >= _shows.Count || fromIndex == toIndex)
                return;

            var show = _shows[fromIndex];
            _shows.RemoveAt(fromIndex);
            _shows.Insert(toIndex, show);
        }

        public void RefreshSongEntries()
        {
            foreach (var show in _shows)
            {
                show.RefreshSongEntries();
            }
        }

        public override BasePreset CopyWithNewName(string name)
        {
            var shows = new TourShow[_shows.Count];

            for (var i = 0; i < _shows.Count; i++)
            {
                shows[i] = new TourShow(_shows[i]);
            }

            // The copies have new Ids, so the shows they were added after do too.
            for (var i = 0; i < shows.Length; i++)
            {
                if (shows[i].ParentId is { } parentId)
                {
                    var parent = _shows.FindIndex(show => show.Id == parentId);
                    shows[i].ParentId = parent >= 0 ? shows[parent].Id : null;
                }
            }

            // TODO: Create extra content folder and copy content from source preset

            return new TourPreset(Guid.NewGuid(), name, Description, BackgroundImageName?.Name, Source, false, shows)
            {
                CreateYourOwn = CreateYourOwn,
            };
        }

        public override string ToString()
        {
            return $"TourPreset: {Title}, Shows: {Shows.Count}";
        }
    }
}